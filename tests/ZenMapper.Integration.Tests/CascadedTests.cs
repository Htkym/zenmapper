using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using global::Zendiator;
using global::Zendiator.PubSub;
using global::ZenValidation;
using ZenMapper.Zendiator;
using ZenMapper.ZenValidation;

namespace ZenMapper.Integration.Tests;

[GenerateRequestJsonPolymorphism]
public abstract partial record OutboxRecord;
public sealed record Stored(int Id, ulong Changes) : OutboxRecord;
public sealed record Changed(int Id, ulong Changes) : INotification;

public enum Failure { None, Save, Outbox, Commit }

public sealed class Journal : IOutboxSink
{
    public SqliteConnection Database { get; }
    public SqliteTransaction? Transaction { get; set; }
    public List<string> Trace { get; } = [];
    public Failure FailAt { get; set; }

    public Journal(SqliteConnection database)
    {
        Database = database;
        database.Open();
        using var create = database.CreateCommand();
        create.CommandText = """
            PRAGMA foreign_keys = ON;
            CREATE TABLE invoices (id INTEGER PRIMARY KEY, total INTEGER);
            INSERT INTO invoices VALUES (7, 100);
            CREATE TABLE outbox (
                id INTEGER REFERENCES invoices(id) DEFERRABLE INITIALLY DEFERRED,
                changes INTEGER);
            """;
        create.ExecuteNonQuery();
    }

    public void Write(string sql, int id, long value)
    {
        using var command = Database.CreateCommand();
        command.Transaction = Transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$value", value);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    public (int Total, int Count) ReadCommitted()
    {
        using var read = Database.CreateCommand();
        read.CommandText = "SELECT total, (SELECT COUNT(*) FROM outbox) FROM invoices WHERE id = 7";
        using var reader = read.ExecuteReader();
        Assert.True(reader.Read());
        return (reader.GetInt32(0), reader.GetInt32(1));
    }

    public async ValueTask EnqueueAsync<TMessage>(TMessage message, CancellationToken cancellationToken)
    {
        await Task.Yield();
        var stored = Assert.IsType<Stored>(message);
        var id = FailAt == Failure.Commit ? -1 : stored.Id;
        Write("INSERT INTO outbox VALUES ($id, $value)", id, unchecked((long)stored.Changes));
        Trace.Add($"outbox:{stored.Id}:{stored.Changes}");
        if (FailAt == Failure.Outbox) throw new IOException("Outbox");
    }
}

public sealed class Commit(Journal journal) : IMiddleware<Save, InvoiceDto>
{
    public async ValueTask<InvoiceDto> InvokeAsync<TNext>(Save request, TNext next, CancellationToken token)
        where TNext : struct, IContinuation<Save, InvoiceDto>
    {
        using var transaction = journal.Database.BeginTransaction();
        journal.Transaction = transaction;
        journal.Trace.Add("begin");
        try
        {
            var response = await next.InvokeAsync(request, token);
            transaction.Commit();
            journal.Trace.Add("commit");
            return response;
        }
        finally
        {
            journal.Transaction = null;
        }
    }
}

public sealed record Save(Invoice Target, InvoicePatch Patch) : IRequest<Cascaded<InvoiceDto, Stored, Changed>>;

[Handler]
public sealed class SaveHandler(IMapper mapper, IValidator<Invoice> validator, Journal journal)
    : IRequestHandler<Save, Cascaded<InvoiceDto, Stored, Changed>>
{
    public ValueTask<Cascaded<InvoiceDto, Stored, Changed>> HandleAsync(Save request, CancellationToken cancellationToken)
    {
        var target = request.Target;
        var outcome = mapper.PatchAndValidate(request.Patch, target, validator);
        if (!outcome.IsValid) throw new InvalidOperationException("Rejected");
        if (outcome.HasChanges)
        {
            journal.Write("UPDATE invoices SET total = $value WHERE id = $id", target.Id, target.Total);
            journal.Trace.Add("save");
            if (journal.FailAt == Failure.Save) throw new IOException("Save");
        }
        return new(outcome.Patch.ToCascaded<Invoice, InvoiceDto, Stored, Changed>(in target, mapper,
            static (in Invoice invoice, PatchMask<Invoice> mask) => new(invoice.Id, mask.Low),
            static (in Invoice invoice, PatchMask<Invoice> mask) => new(invoice.Id, mask.Low)));
    }
}

[Handler]
public sealed class StaticSubscriber(Journal journal) : INotificationHandler<Changed>
{
    public ValueTask HandleAsync(Changed notification, CancellationToken cancellationToken)
    {
        Assert.Equal((90, 1), journal.ReadCommitted());
        journal.Trace.Add($"static:{notification.Id}:{notification.Changes}");
        return default;
    }
}

public sealed class CascadedTests
{
    [Theory]
    [InlineData(Failure.None, 90)]
    [InlineData(Failure.None, 100)]
    [InlineData(Failure.None, 5)]
    [InlineData(Failure.Save, 90)]
    [InlineData(Failure.Outbox, 90)]
    [InlineData(Failure.Commit, 90)]
    public async Task OnlyCommittedChangesReachBothSubscriberKinds(Failure failure, int total)
    {
        var services = new ServiceCollection();
        DispatchTests.Register(services);
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var journal = scope.ServiceProvider.GetRequiredService<Journal>();
        journal.FailAt = failure;
        var mediator = scope.ServiceProvider.GetRequiredService<IZendiator>();
        using var subscription = scope.ServiceProvider.GetRequiredService<ISubscriber<Changed>>()
            .Subscribe(message => journal.Trace.Add($"dynamic:{message.Id}:{message.Changes}"));
        var target = new Invoice { Id = 7, Total = 100, Discount = 10 };
        var request = new Save(target, new(total));
        var token = TestContext.Current.CancellationToken;
        if (failure == Failure.Commit)
        {
            var error = await Assert.ThrowsAsync<SqliteException>(async () => await mediator.SendAsync(request, token));
            Assert.Equal(787, error.SqliteExtendedErrorCode);
        }
        else if (failure != Failure.None)
        {
            var error = await Assert.ThrowsAsync<IOException>(async () => await mediator.SendAsync(request, token));
            Assert.Equal(failure.ToString(), error.Message);
        }
        else if (total < 10)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(async () => await mediator.SendAsync(request, token));
            Assert.Equal("Rejected", error.Message);
            Assert.Equal(100, target.Total);
        }
        else
        {
            Assert.Equal(new InvoiceDto(7, total, 10), await mediator.SendAsync(request, token));
        }
        string[] expected = failure switch
        {
            Failure.Save => ["begin", "save"],
            Failure.Outbox or Failure.Commit => ["begin", "save", "outbox:7:2"],
            _ when total < 10 => ["begin"],
            _ when total == 100 => ["begin", "commit"],
            _ => ["begin", "save", "outbox:7:2", "commit", "static:7:2", "dynamic:7:2"]
        };
        Assert.Equal(expected, journal.Trace);
        Assert.Equal(failure == Failure.None && total == 90 ? (90, 1) : (100, 0), journal.ReadCommitted());
    }

    [Fact]
    public async Task PubSubMappingDisposesTheSubscriptionWithTheEnumerator()
    {
        var services = new ServiceCollection();
        DispatchTests.Register(services);
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var token = TestContext.Current.CancellationToken;
        var subscriber = scope.ServiceProvider.GetRequiredService<ISubscriber<Invoice>>();
        var publisher = scope.ServiceProvider.GetRequiredService<IPublisher<Invoice>>();
        var mapped = subscriber.StreamAsync(cancellationToken: token)
            .MapStreamAsync<Invoice, InvoiceDto>(scope.ServiceProvider.GetRequiredService<IMapper>(), token);
        await using (var iterator = mapped.GetAsyncEnumerator(token))
        {
            var read = iterator.MoveNextAsync();
            Assert.Equal(1, subscriber.SubscriberCount);
            await publisher.PublishAsync(new Invoice { Id = 6, Total = 40, Discount = 4 }, token);
            Assert.True(await read);
            Assert.Equal(new InvoiceDto(6, 40, 4), iterator.Current);
        }
        Assert.Equal(0, subscriber.SubscriberCount);
    }

    [Fact]
    public void UnchangedPatchOmitsBothReferenceAndValueEvents()
    {
        var invoice = new Invoice { Id = 7, Total = 10, Discount = 4 };
        var patch = default(PatchResult<Invoice>);
        var mapper = AppZenMapper.Default;
        var byReference = patch.ToCascaded<Invoice, InvoiceDto, Changed>(invoice, mapper,
            static (in Invoice _, PatchMask<Invoice> _) => throw new InvalidOperationException());
        var byValue = patch.ToCascadedValue<Invoice, InvoiceDto, ulong>(invoice, mapper,
            static (in Invoice _, PatchMask<Invoice> _) => throw new InvalidOperationException());
        Assert.Null(byReference.Message);
        Assert.Null(byValue.Message);
        Assert.Equal(new InvoiceDto(7, 10, 4), byReference.Response);
        Assert.Equal(byReference.Response, byValue.Response);
    }
}

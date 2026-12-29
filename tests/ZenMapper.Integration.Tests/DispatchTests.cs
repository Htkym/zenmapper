using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using global::Zendiator;
using ZenValidation;
using ZenValidation.Zendiator;
using ZenMapper.Zendiator;

namespace ZenMapper.Integration.Tests;

[MapResultTo]
public sealed record Fetch(Invoice Invoice) : IRequest<MappedResponse<Invoice, InvoiceDto>>
{
    [Handler]
    public static ValueTask<MappedResponse<Invoice, InvoiceDto>> HandleAsync(Fetch request)
        => new(new MappedResponse<Invoice, InvoiceDto>(request.Invoice));
}

public readonly record struct Observed(IMapper? Mapper) : IMappedResponse<Observed>
{
    public Observed Map(IMapper mapper) => new(mapper);
}

[ZenValidator]
public sealed partial class ScopeRules : Validator<InspectScope>
{
    protected override void DefineRules(RuleBuilder<InspectScope> rules) =>
        rules.For(x => x.Number).GreaterThan(0);
}

public sealed record InspectScope(int Number) : ISyncRequest<Observed>, IValidatedOrThrow
{
    [Handler]
    public static Observed Handle(InspectScope request) => default;
}

public sealed class DispatchTests
{
    internal static void Register(IServiceCollection services)
    {
        services.AddSingleton(InvoiceRules.Instance);
        services.AddSingleton<IValidator<InspectScope>>(ScopeRules.Instance);
        services.AddZenMapper<AppZenMapper>(static _ => new AppZenMapper());
        services.AddScoped(static _ => new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:"));
        services.AddScoped<Journal>();
        services.AddScoped<IOutboxSink>(static provider => provider.GetRequiredService<Journal>());
        services.AddZendiator(c =>
        {
            c.AddModule<ZenValidationModule>();
            c.AddModule<ZenMapperModule>();
            c.UseMiddleware<Commit>();
            c.UsePubSub();
        });
    }

    [Fact]
    public async Task MappedResponsesUseTheCurrentScope()
    {
        var services = new ServiceCollection();
        Register(services);
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        IMapper? previous = null;
        for (int i = 0; i < 2; i++)
        {
            await using var scope = provider.CreateAsyncScope();
            var mediator = scope.ServiceProvider.GetRequiredService<IZendiator>();
            var token = TestContext.Current.CancellationToken;
            Assert.Throws<ValidationException>(() => mediator.Send(new InspectScope(0), token));
            var observed = mediator.Send(new InspectScope(1), token);
            Assert.Same(scope.ServiceProvider.GetRequiredService<IMapper>(), observed.Mapper);
            Assert.NotSame(previous, observed.Mapper);
            var response = await mediator.SendAsync(new Fetch(new() { Id = 7, Total = 20, Discount = 3 }), token);
            Assert.Equal(new InvoiceDto(7, 20, 3), response.Value);
            previous = observed.Mapper;
        }
    }

    [Fact]
    public async Task MappingStreamsRejectsAnUnregisteredWiderDestination()
    {
        var token = TestContext.Current.CancellationToken;
        var mapped = AsyncEnumerable.Repeat(new Invoice(), 1).MapStreamAsync<Invoice, object>(AppZenMapper.Default, token);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => mapped.ToArrayAsync(token).AsTask());
        Assert.Contains(typeof(object).FullName!, error.Message);
    }

    [Fact]
    public async Task MappingStreamsReadsOneItemAtATimeAndDisposesOnCancellation()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var count = 0;
        var disposed = false;
        var mapped = Rows(stop.Token).MapStreamAsync<Invoice, InvoiceDto>(AppZenMapper.Default, stop.Token);
        await using var iterator = mapped.GetAsyncEnumerator(stop.Token);
        Assert.Equal(0, count);
        Assert.True(await iterator.MoveNextAsync());
        Assert.Equal(new InvoiceDto(1, 10, 0), iterator.Current);
        Assert.Equal(1, count);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await iterator.MoveNextAsync());
        Assert.True(disposed);

        async IAsyncEnumerable<Invoice> Rows([EnumeratorCancellation] CancellationToken token = default)
        {
            try
            {
                while (true)
                {
                    await Task.Yield();
                    token.ThrowIfCancellationRequested();
                    yield return new Invoice { Id = ++count, Total = 10 };
                }
            }
            finally
            {
                disposed = true;
            }
        }
    }
}

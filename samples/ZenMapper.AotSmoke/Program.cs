using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using ZenMapper;
using ZenMapper.Zendiator;
using Zendiator;

namespace Smoke;

public sealed record Order(int Id, string? Note);
public sealed record View
{
    public int Id { get; set; }
    public string? Note { get; set; }
}

public readonly record struct Edit(PatchValue<string> Note, PatchValue<int> Id);
public readonly record struct Row(string Number);
public readonly record struct Parsed(int Number);
public readonly record struct Point(int X, int Y);
public readonly record struct Pixel(int X, int Y);

public sealed class SmokeProfile : Profile
{
    public SmokeProfile()
    {
        CreateMap<Order, View>();
        CreateMap<Edit, View>().EnablePatch();
        CreateMap<Row, Parsed>().EnableTryMap();
        CreateMap<Point, Pixel>();
    }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(Edit))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(int))]
internal partial class Payload : JsonSerializerContext;

[MapResultTo]
public sealed record Fetch(Order Order) : IRequest<MappedResponse<Order, View>>
{
    [Handler]
    public static ValueTask<MappedResponse<Order, View>> HandleAsync(Fetch request)
        => new(new MappedResponse<Order, View>(request.Order));
}

internal static class Program
{
    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Native AOT mapping verification failed.");
    }

    private static async Task Main()
    {
        var order = new Order(9, "first");
        var mapper = AppZenMapper.Default;
        var view = mapper.Map<Order, View>(order);
        Require(view == new View { Id = 9, Note = "first" });
        var json = """{"Note":null}""";
        var edit = JsonSerializer.Deserialize(json, Payload.Default.Edit);
        Require(edit.Note.IsNull && !edit.Id.IsSpecified);
        Require(JsonSerializer.Serialize(edit, Payload.Default.Edit) == json);
        var patch = mapper.Patch(edit, view);
        Require(view.Note == null && view.Id == 9 && patch.Mask == ViewMembers.Note.Mask);
        var update = JsonSerializer.Deserialize("""{"Note":"second","Id":7}""", Payload.Default.Edit);
        Require(mapper.Patch(update, view).ChangedCount == 2 && view.Note == "second" && view.Id == 7);
        var fail = mapper.TryMap<Row, Parsed>(new("bad"));
        Require(fail.ErrorCount == 1 && fail.GetError(0).MemberName == "Number");
        var amount = Measure(mapper, order, view, edit, 100);
        Require(amount >= 0);
        var bytes = Measure(mapper, order, view, edit, 10000);
        Require(bytes == 0);
        var services = new ServiceCollection().AddZenMapper();
        services.AddZendiator();
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IZendiator>();
        var result = await mediator.SendAsync(new Fetch(order));
        Require(result.Value == new View { Id = 9, Note = "first" });
        Console.WriteLine($"Native AOT verification passed. 10000 typed map, update, patch, span and TryMap batches allocated {bytes} B.");
    }

    private static long Measure(IMapper mapper, Order order, View view, Edit edit, int count)
    {
        ReadOnlySpan<Point> source = [new(1, 2), new(3, 4)];
        Span<Pixel> destination = stackalloc Pixel[2];
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < count; i++)
        {
            var point = mapper.Map<Point, Pixel>(new(i, 3));
            mapper.MapInto(order, view);
            Require(point.X == i && view.Note == "first" && view.Id == 9);
            Require(mapper.Patch(edit, view).ChangedCount == 1 && view.Note == null);
            Require(!mapper.Patch(edit, view).HasChanges);
            mapper.MapInto(source, destination);
            Require(destination[1] == new Pixel(3, 4));
            Require(mapper.TryMap<Row, Parsed>(new("123")).Value.Number == 123);
            Require(mapper.TryMap<Row, Parsed>(new("bad")).ErrorCount == 1);
        }
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}

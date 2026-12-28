using Microsoft.Extensions.DependencyInjection;
using System.Runtime.CompilerServices;

namespace ZenMapper.Allocation.Tests;

public readonly record struct Point(double X, double Y, int Z, int W);
public readonly record struct Position(double X, double Y, int Z, int W);
public record Line(int Id, decimal Price, int Count, string? Text);
public class Row
{
    public int Id { get; set; }
    public decimal Total { get; set; }
    public string Text { get; set; } = "";
}
public record Address(string? City);
public record Customer(Address? Address);
public record Order(Customer? Customer, List<Line> Lines, Address Home);
public record OrderView(string? CustomerAddressCity, List<Row> Lines, Address Home);

public record Invoice(Address Home, List<Address> History);
public record InvoiceCopy(Address Home, List<Address> History);

public sealed class SalesProfile : Profile
{
    public SalesProfile()
    {
        CreateMap<Point, Position>().ReverseMap();
        CreateMap<Line, Row>()
            .ForMember(d => d.Total, o => o.MapFrom(s => s.Price * s.Count))
            .ForMember(d => d.Text, o => o.NullSubstitute("N/A"));
        CreateMap<Order, OrderView>();
        CreateMap<Invoice, InvoiceCopy>().CloneReferences();
    }
}

[ZenMapperComposition(typeof(SalesProfile))]
public sealed partial class AppZenMapper;

public sealed class Mappings
{
    private static readonly Line Input = new(7, 14.5m, 2, null);
    private static readonly Point Origin = new(1.5, 2.5, 3, 4);
    private static readonly Row Target = new();
    private static readonly Point[] Points = Enumerable.Range(0, 1000).Select(i => Origin with { Z = i }).ToArray();
    private static readonly Position[] Positions = new Position[1000];
    private static readonly List<Line> Lines = Enumerable.Repeat(Input, 1000).ToList();
    private static readonly List<Point> Values = [.. Points];
    private static readonly List<Line> Short = [.. Lines.Take(10)];

    [Fact]
    public void ComposedMapsShareOnlyShallowReferences()
    {
        using var provider = new ServiceCollection().AddZenMapper().BuildServiceProvider();
        using var scope = provider.CreateScope();
        var mapper = scope.ServiceProvider.GetRequiredService<IMapper>();
        Assert.Same(AppZenMapper.Default, mapper);
        var order = new Order(null, [Input], new("Tokyo"));
        var view = mapper.Map<Order, OrderView>(order);
        Assert.Same(order.Home, view.Home);
        var copy = SalesProfileMaps.MapToInvoiceCopy(new(order.Home, [order.Home]));
        Assert.NotSame(order.Home, copy.Home);
        Assert.NotSame(order.Home, Assert.Single(copy.History));
        Assert.Equal(order.Home.City, copy.Home.City);
        Assert.Null(view.CustomerAddressCity);
        Assert.Equal("Kyoto", SalesProfileMaps.MapToOrderView(order with { Customer = new(new("Kyoto")) }).CustomerAddressCity);
        Assert.Equal(29, Assert.Single(view.Lines).Total);
        Assert.Equal("N/A", view.Lines[0].Text);
        Assert.Equal(Origin, SalesProfileMaps.MapToPoint(mapper.Map<Position>(Origin)));
        Assert.Throws<ArgumentException>(() => SalesProfileMaps.MapIntoSpan(Points, new Position[10]));
        mapper.MapInto<Point, Position>(Points.AsSpan(), Positions);
        Assert.Equal(999, Positions[^1].Z);
    }

    [Fact]
    public void OnlyResultsConsumeManagedMemory()
    {
        Assert.Equal(24, Unsafe.SizeOf<Position>());
        IMapper mapper = AppZenMapper.Default;
        Assert.Equal(0, Measure(() => SalesProfileMaps.MapToPosition(Origin)));
        Assert.Equal(0, Measure(() => mapper.Map<Point, Position>(Origin)));
        Assert.Equal(0, Measure(() => { mapper.MapInto(Input, Target); return Target.Total; }));
        Assert.Equal(29, Target.Total);
        Assert.Equal(0, Measure(() => { SalesProfileMaps.MapIntoSpan(Points, Positions); return Positions[^1]; }));
        var bytes = Measure(() => new Row { Id = Input.Id, Text = Input.Text ?? "N/A", Total = Input.Price * Input.Count });
        Assert.True(bytes > 0);
        Assert.Equal(bytes, Measure(() => SalesProfileMaps.MapToRow(Input)));
        Assert.Equal(bytes, Measure(() => mapper.Map<Line, Row>(Input)));
        Assert.Equal(Measure(() => Manual(Short)), Measure(() => SalesProfileMaps.MapToRowList(Short)));
        Assert.Equal(Measure(() => Manual(Lines)), Measure(() => mapper.Map<List<Line>, List<Row>>(Lines)));
        Assert.Equal(Measure(() => new List<Position>(Values.Count)), Measure(() => SalesProfileMaps.MapToPositionList(Values)));
        Assert.Equal(999, SalesProfileMaps.MapToPositionList(Values)[^1].Z);
    }

    private static List<Row> Manual(List<Line> source)
    {
        var rows = new List<Row>(source.Count);
        foreach (var x in source) rows.Add(new() { Id = x.Id, Total = x.Price * x.Count, Text = x.Text ?? "N/A" });
        return rows;
    }

    private static long Measure<T>(Func<T> action)
    {
        T result = default!;
        for (int i = 0; i < 128; i++) result = action();
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 256; i++) result = action();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        GC.KeepAlive(result);
        return bytes;
    }
}

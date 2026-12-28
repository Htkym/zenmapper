using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.DependencyInjection;

namespace ZenMapper.Benchmarks;

public abstract class ScopedSuite<T> : Suite<T>
{
    private readonly ServiceProvider _provider = RuntimeMappers.Provider();
    private readonly IServiceScope _scope;
    protected readonly IMapper Zen;
    protected readonly IMapper Constructor;
    protected readonly ZMapper.IMapper Z;
    protected readonly AutoMapper.IMapper Auto;
    protected readonly DeltaMapper.IMapper Delta;
    protected readonly MapsterMapper.IMapper Adapt;

    protected ScopedSuite()
    {
        _scope = _provider.CreateScope();
        var services = _scope.ServiceProvider;
        Zen = services.GetRequiredService<IMapper>();
        Constructor = services.GetRequiredService<ConstructorMapper>();
        Z = services.GetRequiredService<ZMapper.IMapper>();
        Auto = services.GetRequiredService<AutoMapper.IMapper>();
        Delta = services.GetRequiredService<DeltaMapper.IMapper>();
        Adapt = services.GetRequiredService<MapsterMapper.IMapper>();
    }

    [GlobalCleanup]
    public override void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
    }
}

[BenchmarkCategory("M01", "M13", "IMapper")]
public class ScopedIMapperBenchmarks : ScopedSuite<OrderDto>
{
    internal override int Bytes => 96;
    public override OrderDto Manual() => Handwritten.Map(Inputs.Order);
    [Benchmark] public OrderDto ZenMapper() => Zen.Map<Order, OrderDto>(Inputs.Order);
    [Benchmark] public OrderDto ZenMapperConstructor() => Constructor.Map<Order, OrderDto>(Inputs.Order);
    [Benchmark] public OrderDto ZMapper() => Z.Map<Order, OrderDto>(Inputs.Order);
    [Benchmark] public OrderDto Mapster() => Adapt.Map<Order, OrderDto>(Inputs.Order);
    [Benchmark] public OrderDto DeltaMapper() => Delta.Map<Order, OrderDto>(Inputs.Order);
    [Benchmark] public OrderDto AutoMapper() => Auto.Map<Order, OrderDto>(Inputs.Order);
}

[BenchmarkCategory("M02", "M13", "IMapper")]
public class ScopedStructBenchmarks : ScopedSuite<GeoPointDto>
{
    public override GeoPointDto Manual() => Handwritten.Map(in Inputs.Point);
    [Benchmark] public GeoPointDto ZenMapper() => Zen.Map<GeoPoint, GeoPointDto>(in Inputs.Point);
    [Benchmark] public GeoPointDto ZMapper() => Z.Map<GeoPoint, GeoPointDto>(Inputs.Point);
    [Benchmark] public GeoPointDto Mapster() => Adapt.Map<GeoPoint, GeoPointDto>(Inputs.Point);
    [Benchmark] public GeoPointDto DeltaMapper() => Delta.Map<GeoPoint, GeoPointDto>(Inputs.Point);
    [Benchmark] public GeoPointDto AutoMapper() => Auto.Map<GeoPoint, GeoPointDto>(Inputs.Point);
}

[BenchmarkCategory("M03", "IMapper")]
public class ScopedConversionBenchmarks : ScopedSuite<Invoice>
{
    private int _index;
    private Sale Next => Inputs.Sales[_index++ & 1];
    internal override int Samples => 2;
    internal override int Bytes => 96;
    public override Invoice Manual() => Handwritten.Map(Next);
    [Benchmark] public Invoice ZenMapper() => Zen.Map<Sale, Invoice>(Next);
    [Benchmark] public Invoice ZMapper() => Z.Map<Sale, Invoice>(Next);
    [Benchmark] public Invoice Mapster() => Adapt.Map<Sale, Invoice>(Next);
    [Benchmark] public Invoice AutoMapper() => Auto.Map<Sale, Invoice>(Next);
}

[BenchmarkCategory("M04", "IMapper")]
public class ScopedNestedBenchmarks : ScopedSuite<ShipmentDto>
{
    private int _index;
    private Shipment Next => Inputs.Shipments[_index++ & 3];
    internal override int Samples => 4;
    internal override int Bytes => 76;
    public override ShipmentDto Manual() => Handwritten.Map(Next);
    [Benchmark] public ShipmentDto ZenMapper() => Zen.Map<Shipment, ShipmentDto>(Next);
    [Benchmark] public ShipmentDto ZenMapperConstructor() => Constructor.Map<Shipment, ShipmentDto>(Next);
    [Benchmark] public ShipmentDto ZMapper() => Z.Map<Shipment, ShipmentDto>(Next);
    [Benchmark] public ShipmentDto Mapster() => Adapt.Map<Shipment, ShipmentDto>(Next);
    [Benchmark] public ShipmentDto AutoMapper() => Auto.Map<Shipment, ShipmentDto>(Next);
}

[BenchmarkCategory("M05", "IMapper")]
public class ScopedCollection10Benchmarks() : ScopedCollectionBenchmarks(10);

[BenchmarkCategory("M06", "IMapper")]
public class ScopedCollection1000Benchmarks() : ScopedCollectionBenchmarks(1000);

public abstract class ScopedCollectionBenchmarks(int count) : ScopedSuite<List<OrderLineDto>>
{
    private readonly List<OrderLine> _lines = Inputs.Lines(count);
    internal override int Bytes => 56 + 64 * count;
    public override List<OrderLineDto> Manual() => Handwritten.Map(_lines);
    [Benchmark] public List<OrderLineDto> ZenMapper() => Zen.Map<List<OrderLine>, List<OrderLineDto>>(_lines);
    [Benchmark] public List<OrderLineDto> ZenMapperConstructor() => Constructor.Map<List<OrderLine>, List<OrderLineDto>>(_lines);
    [Benchmark] public List<OrderLineDto> ZMapper() => Z.MapList<OrderLine, OrderLineDto>(_lines);
    [Benchmark] public List<OrderLineDto> Mapster() => Adapt.Map<List<OrderLine>, List<OrderLineDto>>(_lines);
    [Benchmark] public List<OrderLineDto> DeltaMapper() => Delta.Map<OrderLine, OrderLineDto>(_lines);
    [Benchmark] public List<OrderLineDto> AutoMapper() => Auto.Map<List<OrderLine>, List<OrderLineDto>>(_lines);
}

[BenchmarkCategory("M06", "IMapper")]
public class ScopedValueCollectionBenchmarks : ScopedSuite<List<GeoPointDto>>
{
    private readonly List<GeoPoint> _points = [.. Inputs.Points];
    internal override int Bytes => 24_056;
    public override List<GeoPointDto> Manual() => Handwritten.Map(_points);
    [Benchmark] public List<GeoPointDto> ZenMapper() => Zen.Map<List<GeoPoint>, List<GeoPointDto>>(_points);
    [Benchmark] public List<GeoPointDto> ZMapper() => Z.MapList<GeoPoint, GeoPointDto>(_points);
    [Benchmark] public List<GeoPointDto> Mapster() => Adapt.Map<List<GeoPoint>, List<GeoPointDto>>(_points);
    [Benchmark] public List<GeoPointDto> DeltaMapper() => Delta.Map<GeoPoint, GeoPointDto>(_points);
    [Benchmark] public List<GeoPointDto> AutoMapper() => Auto.Map<List<GeoPoint>, List<GeoPointDto>>(_points);
}

[BenchmarkCategory("M07", "IMapper")]
public class ScopedUpdateBenchmarks : ScopedSuite<OrderDto>
{
    private readonly OrderDto _target = new();
    private int _index;
    private Order Next => (_index++ & 1) == 0 ? Inputs.Order : Inputs.Other;
    internal override int Samples => 2;
    internal override object Destination => _target;
    public override OrderDto Manual() => Handwritten.Map(Next, _target);

    [Benchmark]
    public OrderDto ZenMapper()
    {
        var source = Next;
        var destination = _target;
        Zen.MapInto(in source, destination);
        return destination;
    }

    [Benchmark] public OrderDto ZMapper() => Z.Map(Next, _target);
    [Benchmark] public OrderDto Mapster() => Adapt.Map(Next, _target);
    [Benchmark] public OrderDto DeltaMapper() => Delta.Map(Next, _target);
    [Benchmark] public OrderDto AutoMapper() => Auto.Map(Next, _target);
}

[BenchmarkCategory("M10", "IMapper", "NewArray")]
public class ScopedArrayBenchmarks : ScopedSuite<GeoPointDto[]>
{
    internal override int Bytes => 24_024;
    public override GeoPointDto[] Manual() => Handwritten.Map(Inputs.Points, new GeoPointDto[Inputs.Points.Length]);
    [Benchmark] public GeoPointDto[] ZenMapper() => Zen.Map<GeoPoint[], GeoPointDto[]>(Inputs.Points);
    [Benchmark] public GeoPointDto[] ZMapperSpan() => Z.MapArray<GeoPoint, GeoPointDto>(Inputs.Points);
    [Benchmark] public GeoPointDto[] Mapster() => Adapt.Map<GeoPoint[], GeoPointDto[]>(Inputs.Points);
    [Benchmark] public GeoPointDto[] AutoMapper() => Auto.Map<GeoPoint[], GeoPointDto[]>(Inputs.Points);
}

[BenchmarkCategory("M10", "IMapper", "ExistingBuffer")]
public class ScopedBufferBenchmarks : ScopedSuite<GeoPointDto[]>
{
    private readonly GeoPointDto[] _buffer = new GeoPointDto[Inputs.Points.Length];
    internal override object Destination => _buffer;
    public override GeoPointDto[] Manual() => Handwritten.Map(Inputs.Points, _buffer);

    [Benchmark]
    public GeoPointDto[] ZenMapper()
    {
        Zen.MapInto<GeoPoint, GeoPointDto>(Inputs.Points, _buffer);
        return _buffer;
    }
}

[BenchmarkCategory("M11", "IMapper")]
public class ScopedPolymorphicBenchmarks : ScopedSuite<NoticeDto>
{
    private int _index;
    private Notice Next => Inputs.Notices[_index++ & 1];
    internal override int Samples => 2;
    internal override int Bytes => 32;
    public override NoticeDto Manual() => Handwritten.Map(Next);
    [Benchmark] public NoticeDto ZenMapper() => Zen.Map<Notice, NoticeDto>(Next);
    [Benchmark] public NoticeDto ZenMapperConstructor() => Constructor.Map<Notice, NoticeDto>(Next);
    [Benchmark] public NoticeDto Mapster() => Adapt.Map<Notice, NoticeDto>(Next);
    [Benchmark] public NoticeDto AutoMapper() => Auto.Map<Notice, NoticeDto>(Next);
}

using BenchmarkDotNet.Attributes;
using Mapster;
using ZMapper;

namespace ZenMapper.Benchmarks;

[BenchmarkCategory("M01", "Direct")]
public class FlatNewDtoBenchmarks : Suite<OrderDto>
{
    internal override int Bytes => 96;
    [Benchmark(Baseline = true)] public override OrderDto Manual() => Handwritten.Map(Inputs.Order);
    [Benchmark] public OrderDto ZenMapper() => ZenProfileMaps.MapToOrderDto(Inputs.Order);
    [Benchmark] public OrderDto ZenMapperConstructor() => ConstructorProfileMaps.MapToOrderDto(Inputs.Order);
    [Benchmark] public OrderDto Mapperly() => MapperlyMaps.Map(Inputs.Order);
    [Benchmark] public OrderDto ZMapperDirect() => Inputs.Order.ToOrderDto();
    [Benchmark] public OrderDto Mapo() => Maps.Mapo.Map(Inputs.Order);
    [Benchmark] public OrderDto Mapster() => TypeAdapter<Order, OrderDto>.Map(Inputs.Order);
    [Benchmark] public OrderDto MapsterCodeGen() => Maps.CodeGen.Map(Inputs.Order);
    [Benchmark] public OrderDto DeltaMapperDirect() => DeltaMaps.MapOrderToOrderDto(Inputs.Order);
    [Benchmark] public OrderDto ZeroAlloc() => ZeroOrders.Map(Inputs.Order);
}

[BenchmarkCategory("M02", "Direct")]
public class FlatStructBenchmarks : Suite<GeoPointDto>
{
    [Benchmark(Baseline = true)] public override GeoPointDto Manual() => Handwritten.Map(in Inputs.Point);
    [Benchmark] public GeoPointDto ZenMapper() => ZenProfileMaps.MapToGeoPointDto(in Inputs.Point);
    [Benchmark] public GeoPointDto Mapperly() => MapperlyMaps.Map(Inputs.Point);
    [Benchmark] public GeoPointDto ZMapperDirect() => Inputs.Point.ToGeoPointDto();
    [Benchmark] public GeoPointDto Mapster() => TypeAdapter<GeoPoint, GeoPointDto>.Map(Inputs.Point);
    [Benchmark] public GeoPointDto MapsterCodeGen() => Maps.CodeGen.Map(Inputs.Point);
    [Benchmark] public GeoPointDto DeltaMapperDirect() => DeltaMaps.MapGeoPointToGeoPointDto(Inputs.Point);
    [Benchmark] public GeoPointDto ZeroAlloc() => ZeroPoints.Map(Inputs.Point);
}

[BenchmarkCategory("M03", "Direct")]
public class PropertyConversionBenchmarks : Suite<Invoice>
{
    private int _index;
    private Sale Next => Inputs.Sales[_index++ & 1];
    internal override int Samples => 2;
    internal override int Bytes => 96;
    [Benchmark(Baseline = true)] public override Invoice Manual() => Handwritten.Map(Next);
    [Benchmark] public Invoice ZenMapper() => ZenProfileMaps.MapToInvoice(Next);
    [Benchmark] public Invoice Mapperly() => MapperlyMaps.Map(Next);
    [Benchmark] public Invoice ZMapperDirect() => Next.ToInvoice();
    [Benchmark] public Invoice Mapo() => Maps.Mapo.Map(Next);
    [Benchmark] public Invoice Mapster() => TypeAdapter<Sale, Invoice>.Map(Next);
    [Benchmark] public Invoice MapsterCodeGen() => Maps.CodeGen.Map(Next);
}

[BenchmarkCategory("M04", "Direct")]
public class NestedFlatteningBenchmarks : Suite<ShipmentDto>
{
    private int _index;
    private Shipment Next => Inputs.Shipments[_index++ & 3];
    internal override int Samples => 4;
    internal override int Bytes => 76;
    [Benchmark(Baseline = true)] public override ShipmentDto Manual() => Handwritten.Map(Next);
    [Benchmark] public ShipmentDto ZenMapper() => ZenProfileMaps.MapToShipmentDto(Next);
    [Benchmark] public ShipmentDto ZenMapperConstructor() => ConstructorProfileMaps.MapToShipmentDto(Next);
    [Benchmark] public ShipmentDto Mapperly() => MapperlyMaps.Map(Next);
    [Benchmark] public ShipmentDto ZMapperDirect() => Next.ToShipmentDto();
    [Benchmark] public ShipmentDto Mapo() => Maps.Mapo.Map(Next);
    [Benchmark] public ShipmentDto Mapster() => TypeAdapter<Shipment, ShipmentDto>.Map(Next);
    [Benchmark] public ShipmentDto MapsterCodeGen() => Maps.CodeGen.Map(Next);
}

[BenchmarkCategory("M11", "Direct")]
public class PolymorphicBenchmarks : Suite<NoticeDto>
{
    private int _index;
    private Notice Next => Inputs.Notices[_index++ & 1];
    internal override int Samples => 2;
    internal override int Bytes => 32;
    [Benchmark(Baseline = true)] public override NoticeDto Manual() => Handwritten.Map(Next);
    [Benchmark] public NoticeDto ZenMapper() => ZenProfileMaps.MapToNoticeDto(Next);
    [Benchmark] public NoticeDto ZenMapperConstructor() => ConstructorProfileMaps.MapToNoticeDto(Next);
    [Benchmark] public NoticeDto Mapperly() => MapperlyMaps.Map(Next);
    [Benchmark] public NoticeDto Mapo() => Maps.Mapo.Map(Next);
    [Benchmark] public NoticeDto Mapster() => TypeAdapter<Notice, NoticeDto>.Map(Next);
    [Benchmark] public NoticeDto MapsterCodeGen() => Maps.CodeGen.Map(Next);
    [Benchmark] public NoticeDto ZeroAlloc() => ZeroPayments.Map(Next);
}

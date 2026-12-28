using BenchmarkDotNet.Attributes;
using Mapster;

namespace ZenMapper.Benchmarks;

[BenchmarkCategory("M05", "Direct")]
public class Collection10Benchmarks() : CollectionBenchmarks(10);

[BenchmarkCategory("M06", "Direct")]
public class Collection1000Benchmarks() : CollectionBenchmarks(1000);

public abstract class CollectionBenchmarks(int count) : Suite<List<OrderLineDto>>
{
    private readonly List<OrderLine> _lines = Inputs.Lines(count);
    internal override int Bytes => 56 + 64 * count;

    [Benchmark(Baseline = true)] public override List<OrderLineDto> Manual() => Handwritten.Map(_lines);
    [Benchmark] public List<OrderLineDto> ZenMapper() => ZenProfileMaps.MapToOrderLineDtoList(_lines);
    [Benchmark] public List<OrderLineDto> ZenMapperConstructor() => ConstructorProfileMaps.MapToOrderLineDtoList(_lines);
    [Benchmark] public List<OrderLineDto> Mapperly() => MapperlyMaps.Map(_lines);
    [Benchmark] public List<OrderLineDto> ZMapperDirect() => Maps.Z.MapList_OrderLine_To_OrderLineDto(_lines);
    [Benchmark] public List<OrderLineDto> Mapo() => Maps.Mapo.Map(_lines);
    [Benchmark] public List<OrderLineDto> Mapster() => TypeAdapter<List<OrderLine>, List<OrderLineDto>>.Map(_lines);
    [Benchmark] public List<OrderLineDto> MapsterCodeGen() => Maps.CodeGen.Map(_lines);
    [Benchmark] public List<OrderLineDto> ZeroAlloc() => ZeroLines.Map(_lines);
}

[BenchmarkCategory("M06", "Direct")]
public class ValueCollection1000Benchmarks : Suite<List<GeoPointDto>>
{
    private readonly List<GeoPoint> _points = [.. Inputs.Points];
    internal override int Bytes => 24_056;
    [Benchmark(Baseline = true)] public override List<GeoPointDto> Manual() => Handwritten.Map(_points);
    [Benchmark] public List<GeoPointDto> ZenMapper() => ZenProfileMaps.MapToGeoPointDtoList(_points);
    [Benchmark] public List<GeoPointDto> Mapperly() => MapperlyMaps.Map(_points);
    [Benchmark] public List<GeoPointDto> ZMapperDirect() => Maps.Z.MapList_GeoPoint_To_GeoPointDto(_points);
    [Benchmark] public List<GeoPointDto> Mapster() => TypeAdapter<List<GeoPoint>, List<GeoPointDto>>.Map(_points);
    [Benchmark] public List<GeoPointDto> MapsterCodeGen() => Maps.CodeGen.Map(_points);
    [Benchmark] public List<GeoPointDto> ZeroAlloc() => ZeroPoints.Map(_points);
}

[BenchmarkCategory("M10", "NewArray")]
public class BulkNewArrayBenchmarks : Suite<GeoPointDto[]>
{
    internal override int Bytes => 24_024;
    [Benchmark(Baseline = true)] public override GeoPointDto[] Manual() => Handwritten.Map(Inputs.Points, new GeoPointDto[Inputs.Points.Length]);
    [Benchmark] public GeoPointDto[] ZenMapper() => ZenProfileMaps.MapToGeoPointDtoArray(Inputs.Points);
    [Benchmark] public GeoPointDto[] Mapperly() => MapperlyMaps.Map(Inputs.Points);
    [Benchmark] public GeoPointDto[] ZMapperSpan() => Maps.Z.MapArray_GeoPoint_To_GeoPointDto(Inputs.Points);
    [Benchmark] public GeoPointDto[] ZeroAlloc() => ZeroPoints.Map(Inputs.Points);
    [Benchmark] public GeoPointDto[] Mapster() => TypeAdapter<GeoPoint[], GeoPointDto[]>.Map(Inputs.Points);
}

[BenchmarkCategory("M10", "ExistingBuffer")]
public class BulkExistingBufferBenchmarks : Suite<GeoPointDto[]>
{
    private readonly GeoPointDto[] _buffer = new GeoPointDto[Inputs.Points.Length];
    internal override object Destination => _buffer;

    [Benchmark(Baseline = true)] public override GeoPointDto[] Manual() => Handwritten.Map(Inputs.Points, _buffer);

    [Benchmark]
    public GeoPointDto[] ZenMapper()
    {
        ZenProfileMaps.MapIntoSpan(Inputs.Points, _buffer);
        return _buffer;
    }
}

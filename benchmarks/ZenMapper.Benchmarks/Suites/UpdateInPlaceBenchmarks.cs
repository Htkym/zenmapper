using BenchmarkDotNet.Attributes;
using Mapster;

namespace ZenMapper.Benchmarks;

[BenchmarkCategory("M07", "Direct")]
public class UpdateInPlaceBenchmarks : Suite<OrderDto>
{
    private readonly OrderDto _target = new();
    private int _index;
    private Order Next => (_index++ & 1) == 0 ? Inputs.Order : Inputs.Other;
    internal override int Samples => 2;
    internal override object Destination => _target;
    [Benchmark(Baseline = true)] public override OrderDto Manual() => Handwritten.Map(Next, _target);

    [Benchmark]
    public OrderDto ZenMapper()
    {
        var source = Next;
        var target = _target;
        ZenProfileMaps.MapIntoOrderDto(source, target);
        return target;
    }

    [Benchmark]
    public OrderDto Mapperly()
    {
        var source = Next;
        var target = _target;
        MapperlyMaps.Map(source, target);
        return target;
    }

    [Benchmark]
    public OrderDto Mapo()
    {
        var source = Next;
        var target = _target;
        Maps.Update.ApplyUpdate(source, target);
        return target;
    }

    [Benchmark] public OrderDto ZMapperDirect() => Maps.Z.Map_Order_To_OrderDto(Next, _target);
    [Benchmark] public OrderDto Mapster() => Next.Adapt(_target);
    [Benchmark] public OrderDto MapsterCodeGen() => Maps.CodeGen.Map(Next, _target);

    [Benchmark]
    public OrderDto ZeroAlloc()
    {
        var source = Next;
        var target = _target;
        ZeroOrders.Map(source, target);
        return target;
    }
}

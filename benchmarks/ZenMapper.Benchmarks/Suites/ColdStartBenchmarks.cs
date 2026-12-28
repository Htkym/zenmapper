using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using Microsoft.Extensions.DependencyInjection;
using ZMapper;

namespace ZenMapper.Benchmarks;

[SimpleJob(RunStrategy.ColdStart, launchCount: 8, warmupCount: 0, iterationCount: 1, invocationCount: 1)]
public abstract class ColdSuite : Suite<OrderDto>
{
    protected readonly Order Source = Inputs.Order;
}

[BenchmarkCategory("M14", "Direct")]
public class DirectColdStartBenchmarks : ColdSuite
{
    [Benchmark(Baseline = true)] public override OrderDto Manual() => Handwritten.Map(Source);
    [Benchmark] public OrderDto ZenMapper() => ZenProfileMaps.MapToOrderDto(Source);
    [Benchmark] public OrderDto ZenMapperConstructor() => ConstructorProfileMaps.MapToOrderDto(Source);
    [Benchmark] public OrderDto Mapperly() => MapperlyMaps.Map(Source);
    [Benchmark] public OrderDto ZMapperDirect() => Source.ToOrderDto();
    [Benchmark] public OrderDto Mapo() => new MapoMaps().Map(Source);
    [Benchmark] public OrderDto MapsterCodeGen() => new MapsterMaps().Map(Source);
    [Benchmark] public OrderDto DeltaMapperDirect() => DeltaMaps.MapOrderToOrderDto(Source);
    [Benchmark] public OrderDto ZeroAlloc() => ZeroOrders.Map(Source);
}

[BenchmarkCategory("M14", "IMapper")]
public class ColdStartBenchmarks : ColdSuite
{
    public override OrderDto Manual() => Handwritten.Map(Source);

    [Benchmark]
    public OrderDto ZenMapper()
    {
        using var provider = new ServiceCollection().AddZenMapper().BuildServiceProvider();
        using var scope = provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IMapper>().Map<Order, OrderDto>(Source);
    }

    [Benchmark]
    public OrderDto ZMapper()
    {
        using var provider = new ServiceCollection().AddZMapper().BuildServiceProvider();
        using var scope = provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<global::ZMapper.IMapper>().Map<Order, OrderDto>(Source);
    }

    [Benchmark]
    public OrderDto AutoMapper()
    {
        using var provider = new ServiceCollection().AddSingleton(static _ => RuntimeMappers.Auto()).BuildServiceProvider();
        using var scope = provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<global::AutoMapper.IMapper>().Map<Order, OrderDto>(Source);
    }

    [Benchmark]
    public OrderDto DeltaMapper()
    {
        using var provider = new ServiceCollection().AddSingleton(static _ => RuntimeMappers.Delta()).BuildServiceProvider();
        using var scope = provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<global::DeltaMapper.IMapper>().Map<Order, OrderDto>(Source);
    }

    [Benchmark]
    public OrderDto Mapster()
    {
        using var provider = new ServiceCollection().AddSingleton(static _ => RuntimeMappers.Mapster()).BuildServiceProvider();
        using var scope = provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<MapsterMapper.IMapper>().Map<Order, OrderDto>(Source);
    }
}

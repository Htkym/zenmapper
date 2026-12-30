# ZenMapper for C# and .NET

ZenMapper is a compile-time object mapper for .NET 10 and .NET 11. A Roslyn source generator turns AutoMapper-style `Profile` and `CreateMap` rules into typed DTO mappings. The package includes diagnostics, migration code fixes and Native AOT support.

```sh
dotnet add package ZenMapper --version 0.2.0
```

Use C# 14 or later. NuGet selects the `net10.0` or `net11.0` assembly. Declare your profile in the project that uses the generated methods.

## Map an order

```csharp
using ZenMapper;

var order = new Order(3, 5m, 3);
var dto = OrdersMaps.MapToOrderDto(order);
System.Console.WriteLine(dto.Total);

public record Order(int Id, decimal Price, int Quantity);
public record OrderDto(int Id, decimal Total);

public sealed class Orders : Profile
{
    public Orders() => CreateMap<Order, OrderDto>()
        .ForMember(d => d.Total, o => o.MapFrom(s => s.Price * s.Quantity))
        .EnableProjection();
}
```

The example prints `15`. For typed dispatch, use `AppZenMapper.Default.Map<Order, OrderDto>(order)`. Use `ProjectTo<Order, OrderDto>` with a LINQ query when your EF Core provider can translate the mapping.

Mark sensitive source properties with `[MapSensitive]`. An implicit copy produces `ZMAP0011`. Use `Ignore` or explicitly select the permitted value with `MapFrom`. Run `dotnet build --no-incremental -p:ZenMapperEmitPlan=true` to review `obj/ZenMapperPlan.md`.

Use `EnablePatch()` for partial updates that distinguish missing values from explicit nulls and `EnableTryMap()` for conversions that return errors. For mutable destinations, `MapIntoD` updates an existing instance.

For in-memory collections, pass `OrdersMaps.MapToOrderDto` to `Select` as a method group. When upgrading from 0.1.0, rebuild generated maps and use the exact registered type pair for typed dispatch.

ZenMapper works independently. Add `ZenMapper.ZenValidation` for ZenValidation 0.3.0 or `ZenMapper.Zendiator` for Zendiator 2.2.0. Both adapters can run together.

[Mapping and diagnostic guide](https://github.com/Htkym/zenmapper/blob/main/docs/mapping.md) · [Migrate from AutoMapper](https://github.com/Htkym/zenmapper/blob/main/docs/migration.md) · [Validation and async streams](https://github.com/Htkym/zenmapper/blob/main/docs/integrations.md) · [日本語](https://github.com/Htkym/zenmapper/blob/main/README.ja.md)

## Direct DTO mapping benchmarks

ZenMapper created the first order DTO in **35.4% less time on .NET 10** and **37.0% less on .NET 11** than ZMapper. ZMapper was the fastest alternative in this direct call test. Warm times were within 3.4% of the lowest mean on both runtimes, with overlapping interquartile ranges.

Each cell shows **mean time / managed bytes allocated** per operation. Lists include the whole batch. A dash means no equivalent measurement. † marks a result indistinguishable from an empty call in at least one run.

- BenchmarkDotNet 0.16.0-preview.2, Release build, Windows 11 x64, Intel Core Ultra 7 258V.
- Warm means use 30 observations per implementation after subtracting the empty call, with 90 for direct M04 and M07.
- The profile selects a parameterless constructor with `ConstructUsing` for mutable DTOs with multiple constructors.
- The direct order DTO tests ran separately. M01 measures repeated calls. M14 averages one call in each of 16 fresh processes, excluding process startup.

The M08 and M09 rows marked `+ validation` used ZenValidation 0.1.0. For new projects, [install ZenValidation 0.3.0](https://github.com/Htkym/zenmapper/blob/main/docs/integrations.md#validate-an-invoice) alongside `ZenMapper.ZenValidation`.

### .NET 10

#### New order DTOs and first calls

| Workload (.NET 10.0.16) | ZenMapper 0.1.0 | Mapperly 4.3.1 | ZMapper 1.3.1 | Mapo 1.1.1 | Mapster 10.0.16 | Mapster CodeGen 10.0.16 | DeltaMapper 1.6.0 | ZeroAlloc.Mapping 2.0.1 | Manual |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M01 New order | 7.48 ns / 96 B | 7.79 ns / 96 B | 7.47 ns / 96 B | 10.18 ns / 96 B | 7.82 ns / 96 B | 7.35 ns / 96 B | 8.00 ns / 96 B | 10.25 ns / 96 B | 10.16 ns / 96 B |
| M14 First call | 222.71 µs / 96 B | 350.81 µs / 96 B | 344.99 µs / 96 B | 470.73 µs / 120 B | — | 411.86 µs / 120 B | 356.90 µs / 96 B | 388.65 µs / 96 B | 360.02 µs / 96 B |

#### Other direct calls

| Workload (.NET 10.0.16) | ZenMapper 0.1.0 | Mapperly 4.3.1 | ZMapper 1.3.1 | Mapo 1.1.1 | Mapster 10.0.16 | Mapster CodeGen 10.0.16 | DeltaMapper 1.6.0 | ZeroAlloc.Mapping 2.0.1 | Manual |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M02 Struct | 0.019 ns† / 0 B | 0.020 ns† / 0 B | 0.009 ns† / 0 B | — | 1.88 ns / 0 B | 0.024 ns† / 0 B | 0.032 ns† / 0 B | 0.011 ns† / 0 B | 0.039 ns† / 0 B |
| M03 Conversion | 14.03 ns / 96 B | 14.07 ns / 96 B | 13.99 ns / 96 B | 15.06 ns / 96 B | 14.86 ns / 96 B | 15.64 ns / 96 B | — | — | 15.18 ns / 96 B |
| M04 Nested | 8.44 ns / 76 B | 9.22 ns / 76 B | 9.13 ns / 76 B | 10.03 ns / 76 B | 9.74 ns / 76 B | 9.00 ns / 76 B | — | — | 9.05 ns / 76 B |
| M05 10 lines | 63.87 ns / 696 B | 70.80 ns / 696 B | 80.77 ns / 696 B | 77.28 ns / 696 B | 68.50 ns / 696 B | 74.64 ns / 696 B | — | 79.93 ns / 696 B | 78.70 ns / 696 B |
| M06 1,000 lines | 6,929.72 ns / 64,056 B | 6,826.59 ns / 64,056 B | 6,901.33 ns / 64,056 B | 7,824.78 ns / 64,056 B | 7,097.71 ns / 64,056 B | 7,037.51 ns / 64,056 B | — | 7,774.59 ns / 64,056 B | 8,474.99 ns / 64,056 B |
| M06 1,000 points | 1,261.02 ns / 24,056 B | 2,287.20 ns / 24,056 B | 2,143.82 ns / 24,056 B | — | 2,222.64 ns / 24,056 B | 2,297.56 ns / 24,056 B | — | 2,311.39 ns / 24,056 B | 2,216.41 ns / 24,056 B |
| M07 Update | 2.66 ns / 0 B | 2.99 ns / 0 B | 3.20 ns / 0 B | 2.69 ns / 0 B | 6.87 ns / 0 B | 2.58 ns / 0 B | — | 2.58 ns / 0 B | 3.11 ns / 0 B |
| M08 Unchanged | 3.29 ns / 0 B | — | — | — | — | — | — | — | 2.21 ns / 0 B |
| M08 Unchanged + validation | 3.35 ns / 0 B | — | — | — | — | — | — | — | 2.34 ns / 0 B |
| M09 Two changes | 3.94 ns / 0 B | — | — | — | — | — | — | — | 3.17 ns / 0 B |
| M09 Two changes + validation | 15.45 ns / 0 B | — | — | — | — | — | — | — | 14.84 ns / 0 B |
| M10 Existing span | 249.78 ns / 0 B | — | — | — | — | — | — | — | 692.89 ns / 0 B |
| M10 New array | 811.68 ns / 24,024 B | 1,722.56 ns / 24,024 B | 1,708.55 ns / 24,024 B | — | 1,665.93 ns / 24,024 B | — | — | 1,709.81 ns / 24,024 B | 1,690.99 ns / 24,024 B |
| M11 Derived type | 3.06 ns / 32 B | 4.88 ns / 32 B | — | 3.64 ns / 32 B | 4.08 ns / 32 B | 3.49 ns / 32 B | — | 3.31 ns / 32 B | 3.65 ns / 32 B |
| M12 Valid input | 9.02 ns / 0 B | — | — | — | — | — | — | 47.31 ns / 0 B | 36.39 ns / 0 B |
| M12 One error | 19.83 ns / 0 B | — | — | — | — | — | — | — | 37.49 ns / 0 B |

The M02 struct median was 0.803 ns before subtracting the empty call and 0.024 ns afterward. These timings are too close to the measurement limit to rank.

### .NET 11

#### New order DTOs and first calls

| Workload (.NET 11.0.0) | ZenMapper 0.1.0 | Mapperly 4.3.1 | ZMapper 1.3.1 | Mapo 1.1.1 | Mapster 10.0.16 | Mapster CodeGen 10.0.16 | DeltaMapper 1.6.0 | ZeroAlloc.Mapping 2.0.1 | Manual |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M01 New order | 7.54 ns / 96 B | 7.73 ns / 96 B | 7.30 ns / 96 B | 9.98 ns / 96 B | 7.62 ns / 96 B | 7.35 ns / 96 B | 7.97 ns / 96 B | 10.02 ns / 96 B | 9.98 ns / 96 B |
| M14 First call | 208.54 µs / 96 B | 336.59 µs / 96 B | 330.84 µs / 96 B | 440.19 µs / 120 B | — | 397.12 µs / 120 B | 346.69 µs / 96 B | 395.21 µs / 96 B | 352.97 µs / 96 B |

#### Other direct calls

| Workload (.NET 11.0.0) | ZenMapper 0.1.0 | Mapperly 4.3.1 | ZMapper 1.3.1 | Mapo 1.1.1 | Mapster 10.0.16 | Mapster CodeGen 10.0.16 | DeltaMapper 1.6.0 | ZeroAlloc.Mapping 2.0.1 | Manual |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M02 Struct | 0.027 ns† / 0 B | 0.032 ns† / 0 B | 0.024 ns† / 0 B | — | 1.87 ns / 0 B | 0.025 ns† / 0 B | 0.015 ns† / 0 B | 0.005 ns† / 0 B | 0.024 ns† / 0 B |
| M03 Conversion | 14.05 ns / 96 B | 15.13 ns / 96 B | 14.18 ns / 96 B | 14.26 ns / 96 B | 15.29 ns / 96 B | 14.83 ns / 96 B | — | — | 14.40 ns / 96 B |
| M04 Nested | 8.69 ns / 76 B | 9.68 ns / 76 B | 9.11 ns / 76 B | 9.97 ns / 76 B | 9.75 ns / 76 B | 9.34 ns / 76 B | — | — | 9.47 ns / 76 B |
| M05 10 lines | 64.83 ns / 696 B | 73.56 ns / 696 B | 74.08 ns / 696 B | 80.74 ns / 696 B | 75.92 ns / 696 B | 88.31 ns / 696 B | — | 77.81 ns / 696 B | 83.84 ns / 696 B |
| M06 1,000 lines | 7,324.00 ns / 64,056 B | 7,634.36 ns / 64,056 B | 7,613.49 ns / 64,056 B | 8,158.74 ns / 64,056 B | 7,331.30 ns / 64,056 B | 7,488.63 ns / 64,056 B | — | 7,477.72 ns / 64,056 B | 8,034.17 ns / 64,056 B |
| M06 1,000 points | 1,214.38 ns / 24,056 B | 2,227.34 ns / 24,056 B | 2,158.47 ns / 24,056 B | — | 2,245.16 ns / 24,056 B | 2,331.19 ns / 24,056 B | — | 2,448.88 ns / 24,056 B | 2,204.01 ns / 24,056 B |
| M07 Update | 2.53 ns / 0 B | 3.93 ns / 0 B | 2.81 ns / 0 B | 2.46 ns / 0 B | 6.74 ns / 0 B | 2.62 ns / 0 B | — | 2.53 ns / 0 B | 2.81 ns / 0 B |
| M08 Unchanged | 3.06 ns / 0 B | — | — | — | — | — | — | — | 2.08 ns / 0 B |
| M08 Unchanged + validation | 3.01 ns / 0 B | — | — | — | — | — | — | — | 2.12 ns / 0 B |
| M09 Two changes | 3.52 ns / 0 B | — | — | — | — | — | — | — | 3.12 ns / 0 B |
| M09 Two changes + validation | 16.55 ns / 0 B | — | — | — | — | — | — | — | 15.00 ns / 0 B |
| M10 Existing span | 252.78 ns / 0 B | — | — | — | — | — | — | — | 682.46 ns / 0 B |
| M10 New array | 831.33 ns / 24,024 B | 1,736.42 ns / 24,024 B | 1,785.23 ns / 24,024 B | — | 1,860.75 ns / 24,024 B | — | — | 1,653.73 ns / 24,024 B | 1,690.70 ns / 24,024 B |
| M11 Derived type | 3.00 ns / 32 B | 4.10 ns / 32 B | — | 3.52 ns / 32 B | 3.67 ns / 32 B | 3.02 ns / 32 B | — | 3.15 ns / 32 B | 3.65 ns / 32 B |
| M12 Valid input | 9.79 ns / 0 B | — | — | — | — | — | — | 44.22 ns / 0 B | 33.84 ns / 0 B |
| M12 One error | 18.40 ns / 0 B | — | — | — | — | — | — | — | 32.29 ns / 0 B |

The M02 struct median was 0.849 ns before subtracting the empty call and 0.024 ns afterward. These timings are too close to the measurement limit to rank.

[Scoped mapping and dependency injection results](https://github.com/Htkym/zenmapper#object-mapper-benchmarks-on-net-10-and-net-11)

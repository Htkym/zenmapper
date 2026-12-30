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

ZenMapper had the lowest mean time for the first direct call to create an order DTO (M14). Compared with Mapperly, the next fastest library, it took **32.8% less time on .NET 10** and **36.6% less on .NET 11**. See [how the generator selects a constructor](https://github.com/Htkym/zenmapper/blob/main/docs/performance.md#first-call-and-constructor-selection).

Each cell shows **mean time / managed bytes allocated** per operation. Collections include the whole batch. A dash means there was no equivalent measurement. † marks a result indistinguishable from an empty call in at least one run.

- BenchmarkDotNet 0.16.0-preview.2, Release build, Windows 11 x64, Intel Core Ultra 7 258V.
- Warm means use 30 observations after subtracting empty-call overhead. Each pass contributes 15 observations, with the implementation order reversed in the second pass.
- Mutable DTOs with multiple constructors use `ConstructUsing` to select a parameterless constructor. M14 averages the first call in each of 16 fresh processes, excluding process startup.
- The M08 and M09 rows marked `+ validation` use ZenValidation 0.3.0. [Rejected edits and rollback](https://github.com/Htkym/zenmapper/blob/main/docs/performance.md#patch-and-rollback) have a separate check.

### .NET 10

#### New order DTOs and first calls

| Workload (.NET 10.0.16) | ZenMapper 0.2.0 | Mapperly 4.3.1 | ZMapper 1.3.1 | Mapo 1.1.1 | Mapster 10.0.16 | Mapster CodeGen 10.0.16 | DeltaMapper 1.6.0 | ZeroAlloc.Mapping 2.0.1 | Manual |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M01 New order | 6.74 ns / 96 B | 7.52 ns / 96 B | 7.07 ns / 96 B | 9.58 ns / 96 B | 7.18 ns / 96 B | 7.31 ns / 96 B | 7.38 ns / 96 B | 9.41 ns / 96 B | 9.96 ns / 96 B |
| M14 First call | 210.07 µs / 96 B | 312.64 µs / 96 B | 323.24 µs / 96 B | 429.73 µs / 120 B | — | 371.80 µs / 120 B | 334.61 µs / 96 B | 357.54 µs / 96 B | 337.50 µs / 96 B |

#### Other direct calls

| Workload (.NET 10.0.16) | ZenMapper 0.2.0 | Mapperly 4.3.1 | ZMapper 1.3.1 | Mapo 1.1.1 | Mapster 10.0.16 | Mapster CodeGen 10.0.16 | DeltaMapper 1.6.0 | ZeroAlloc.Mapping 2.0.1 | Manual |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M02 Struct | 0.038 ns† / 0 B | 0.008 ns† / 0 B | 0.008 ns† / 0 B | — | 1.77 ns / 0 B | 0.042 ns† / 0 B | 0.036 ns† / 0 B | 0.004 ns† / 0 B | 0.013 ns† / 0 B |
| M03 Conversion | 12.35 ns / 96 B | 13.44 ns / 96 B | 12.19 ns / 96 B | 13.02 ns / 96 B | 13.08 ns / 96 B | 13.78 ns / 96 B | — | — | 13.22 ns / 96 B |
| M04 Nested | 9.05 ns / 76 B | 10.17 ns / 76 B | 9.99 ns / 76 B | 9.98 ns / 76 B | 8.94 ns / 76 B | 9.17 ns / 76 B | — | — | 8.51 ns / 76 B |
| M05 10 lines | 57.21 ns / 696 B | 64.73 ns / 696 B | 63.37 ns / 696 B | 69.09 ns / 696 B | 67.59 ns / 696 B | 69.07 ns / 696 B | — | 68.01 ns / 696 B | 70.50 ns / 696 B |
| M06 1,000 lines | 6,153.08 ns / 64,056 B | 6,323.77 ns / 64,056 B | 6,189.61 ns / 64,056 B | 6,549.21 ns / 64,056 B | 6,213.68 ns / 64,056 B | 6,146.57 ns / 64,056 B | — | 6,530.18 ns / 64,056 B | 7,203.70 ns / 64,056 B |
| M06 1,000 points | 1,158.28 ns / 24,056 B | 2,105.03 ns / 24,056 B | 2,142.30 ns / 24,056 B | — | 2,155.89 ns / 24,056 B | 2,122.09 ns / 24,056 B | — | 2,137.71 ns / 24,056 B | 2,112.28 ns / 24,056 B |
| M07 Update | 2.31 ns / 0 B | 3.00 ns / 0 B | 2.69 ns / 0 B | 2.27 ns / 0 B | 6.42 ns / 0 B | 2.43 ns / 0 B | — | 2.56 ns / 0 B | 2.88 ns / 0 B |
| M08 Unchanged | 2.07 ns / 0 B | — | — | — | — | — | — | — | 2.16 ns / 0 B |
| M08 Unchanged + validation | 2.11 ns / 0 B | — | — | — | — | — | — | — | 2.10 ns / 0 B |
| M09 Two changes | 2.84 ns / 0 B | — | — | — | — | — | — | — | 3.06 ns / 0 B |
| M09 Two changes + validation | 14.48 ns / 0 B | — | — | — | — | — | — | — | 14.20 ns / 0 B |
| M10 Existing span | 219.48 ns / 0 B | — | — | — | — | — | — | — | 582.05 ns / 0 B |
| M10 New array | 715.57 ns / 24,024 B | 1,528.01 ns / 24,024 B | 1,521.33 ns / 24,024 B | — | 1,512.00 ns / 24,024 B | — | — | 1,520.69 ns / 24,024 B | 1,530.34 ns / 24,024 B |
| M11 Derived type | 3.01 ns / 32 B | 3.83 ns / 32 B | — | 3.13 ns / 32 B | 3.45 ns / 32 B | 2.75 ns / 32 B | — | 2.80 ns / 32 B | 3.63 ns / 32 B |
| M12 Valid input | 8.69 ns / 0 B | — | — | — | — | — | — | 46.54 ns / 0 B | 35.84 ns / 0 B |
| M12 One error | 22.60 ns / 0 B | — | — | — | — | — | — | — | 35.97 ns / 0 B |

The M02 struct median was 0.747 ns before subtracting the empty call and 0.040 ns afterward. These timings are too close to the measurement limit to rank.

### .NET 11

#### New order DTOs and first calls

| Workload (.NET 11.0.1) | ZenMapper 0.2.0 | Mapperly 4.3.1 | ZMapper 1.3.1 | Mapo 1.1.1 | Mapster 10.0.16 | Mapster CodeGen 10.0.16 | DeltaMapper 1.6.0 | ZeroAlloc.Mapping 2.0.1 | Manual |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M01 New order | 7.10 ns / 96 B | 7.75 ns / 96 B | 9.88 ns / 96 B | 12.96 ns / 96 B | 9.08 ns / 96 B | 7.38 ns / 96 B | 7.74 ns / 96 B | 9.76 ns / 96 B | 10.08 ns / 96 B |
| M14 First call | 175.91 µs / 96 B | 277.47 µs / 96 B | 285.56 µs / 96 B | 361.84 µs / 120 B | — | 324.07 µs / 120 B | 311.69 µs / 96 B | 324.93 µs / 96 B | 296.69 µs / 96 B |

#### Other direct calls

| Workload (.NET 11.0.1) | ZenMapper 0.2.0 | Mapperly 4.3.1 | ZMapper 1.3.1 | Mapo 1.1.1 | Mapster 10.0.16 | Mapster CodeGen 10.0.16 | DeltaMapper 1.6.0 | ZeroAlloc.Mapping 2.0.1 | Manual |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| M02 Struct | 0.039 ns† / 0 B | 0.036 ns† / 0 B | 0.023 ns† / 0 B | — | 1.93 ns / 0 B | 0.030 ns† / 0 B | 0.022 ns† / 0 B | 0.084 ns† / 0 B | 0.044 ns† / 0 B |
| M03 Conversion | 15.66 ns / 96 B | 18.16 ns / 96 B | 16.47 ns / 96 B | 17.86 ns / 96 B | 18.08 ns / 96 B | 17.61 ns / 96 B | — | — | 15.77 ns / 96 B |
| M04 Nested | 9.94 ns / 76 B | 11.55 ns / 76 B | 13.96 ns / 76 B | 11.92 ns / 76 B | 12.72 ns / 76 B | 12.12 ns / 76 B | — | — | 10.21 ns / 76 B |
| M05 10 lines | 62.81 ns / 696 B | 72.53 ns / 696 B | 74.91 ns / 696 B | 83.77 ns / 696 B | 71.62 ns / 696 B | 75.12 ns / 696 B | — | 78.99 ns / 696 B | 78.20 ns / 696 B |
| M06 1,000 lines | 6,409.17 ns / 64,056 B | 8,086.70 ns / 64,056 B | 10,022.36 ns / 64,056 B | 7,374.03 ns / 64,056 B | 6,667.39 ns / 64,056 B | 6,719.61 ns / 64,056 B | — | 7,307.58 ns / 64,056 B | 7,680.20 ns / 64,056 B |
| M06 1,000 points | 1,139.04 ns / 24,056 B | 2,031.99 ns / 24,056 B | 2,050.71 ns / 24,056 B | — | 2,062.91 ns / 24,056 B | 2,037.84 ns / 24,056 B | — | 2,027.16 ns / 24,056 B | 2,078.45 ns / 24,056 B |
| M07 Update | 2.91 ns / 0 B | 2.82 ns / 0 B | 2.81 ns / 0 B | 2.63 ns / 0 B | 6.79 ns / 0 B | 2.33 ns / 0 B | — | 2.37 ns / 0 B | 2.82 ns / 0 B |
| M08 Unchanged | 2.30 ns / 0 B | — | — | — | — | — | — | — | 2.50 ns / 0 B |
| M08 Unchanged + validation | 2.04 ns / 0 B | — | — | — | — | — | — | — | 2.15 ns / 0 B |
| M09 Two changes | 3.75 ns / 0 B | — | — | — | — | — | — | — | 3.98 ns / 0 B |
| M09 Two changes + validation | 14.29 ns / 0 B | — | — | — | — | — | — | — | 14.26 ns / 0 B |
| M10 Existing span | 224.52 ns / 0 B | — | — | — | — | — | — | — | 616.15 ns / 0 B |
| M10 New array | 764.46 ns / 24,024 B | 1,623.34 ns / 24,024 B | 1,629.35 ns / 24,024 B | — | 1,654.84 ns / 24,024 B | — | — | 1,638.97 ns / 24,024 B | 1,606.48 ns / 24,024 B |
| M11 Derived type | 3.61 ns / 32 B | 5.13 ns / 32 B | — | 4.19 ns / 32 B | 4.56 ns / 32 B | 3.24 ns / 32 B | — | 3.33 ns / 32 B | 4.40 ns / 32 B |
| M12 Valid input | 11.46 ns / 0 B | — | — | — | — | — | — | 53.54 ns / 0 B | 38.66 ns / 0 B |
| M12 One error | 23.19 ns / 0 B | — | — | — | — | — | — | — | 38.11 ns / 0 B |

The M02 struct median was 0.783 ns before subtracting the empty call and 0.034 ns afterward. These timings are too close to the measurement limit to rank.

[Scoped mapping and dependency injection results](https://github.com/Htkym/zenmapper#object-mapper-benchmarks-on-net-10-and-net-11)

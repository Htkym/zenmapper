# ZenMapper — C# object mapping for .NET

[日本語](README.ja.md) · [Documentation index](llms.txt) · [Mapping rules](docs/mapping.md) · [Migrate from AutoMapper](docs/migration.md) · [ZenValidation and Zendiator](docs/integrations.md) · [Performance](#object-mapper-benchmarks-on-net-10-and-net-11)

ZenMapper turns AutoMapper-style `Profile` declarations into typed C# methods for .NET 10 and .NET 11. Call `OrdersMaps.MapToOrderDto(order)` directly or pass the method to LINQ with `orders.Select(OrdersMaps.MapToOrderDto)`. The profile name tells you which rules apply. Generated maps work with Native AOT.

- **Catch accidental copies at build time.** Mark a source property `[MapSensitive]`. An implicit copy fails with `ZMAP0011` until you explicitly map or ignore it. Review the source expression for each destination in `obj/ZenMapperPlan.md`.
- **Keep partial updates reversible.** `PatchValue<T>` distinguishes a missing field from an explicit null. A generated guard can reject an edit and restore the original values. The [two-field rollback](docs/performance.md#patch-and-rollback) allocated **0 B** after warmup.
- **Parse and copy in batches.** [`TryMap`](docs/mapping.md#handle-invalid-input) returns the path and error code of a bad field. The [measurements](#object-mapper-benchmarks-on-net-10-and-net-11) include valid input and one error at **0 B**, plus the `Bitwise` bulk copy for compatible structs.

## Install ZenMapper from NuGet

The package ships separate `net10.0` and `net11.0` assemblies. Use C# 14 or later. Add it to the project that defines the profiles.

```sh
dotnet add package ZenMapper --version 0.2.0
```

[ZenMapper](src/ZenMapper/README.md) includes the source generator, diagnostics and code fixes. Domain projects can reference the dependency-free [ZenMapper.Abstractions](src/ZenMapper.Abstractions/README.md) for the contracts alone.

## Map an order

Put the models and their mapping rules in `Orders.cs`.

```csharp
using ZenMapper;

namespace Shop;

public sealed record Order(int Id, decimal Price, int Quantity, string? Coupon);

public sealed record OrderDto
{
    public int Id { get; set; }
    public decimal Total { get; set; }
    public string Coupon { get; set; } = "";
}

public sealed class Orders : Profile
{
    public Orders() => CreateMap<Order, OrderDto>()
        .ForMember(d => d.Total, o => o.MapFrom(s => s.Price * s.Quantity))
        .ForMember(d => d.Coupon, o => o.NullSubstitute("NONE"))
        .EnableProjection();
}
```

ZenMapper generates `OrdersMaps` and `AppZenMapper` in `Shop`. Call them from `Program.cs`.

```csharp
using System.Linq;
using Shop;
using ZenMapper;

var order = new Order(7, 12.50m, 3, null);
var dto = OrdersMaps.MapToOrderDto(order);
Order[] orders = [order];
var batch = orders.Select(OrdersMaps.MapToOrderDto).ToArray();
OrdersMaps.MapIntoOrderDto(order with { Quantity = 4 }, dto);

IMapper mapper = AppZenMapper.Default;
var other = mapper.Map<Order, OrderDto>(order);
var query = mapper.ProjectTo<Order, OrderDto>(new[] { order }.AsQueryable());
```

Here `dto.Total` is 50 and `other.Coupon` is `"NONE"`. For DI, import the profile namespace and call `services.AddZenMapper()`. The mapper is a singleton when it needs no services. With a resolver, it uses the current scope.

For a reviewable list of member bindings, run `dotnet build --no-incremental -p:ZenMapperEmitPlan=true` and open `obj/ZenMapperPlan.md`. Each row shows the source expression, null handling, copy policy and supported operations. [See how to handle sensitive fields](docs/mapping.md#review-what-gets-copied).

## Choose a mapping API

| Task | Profile rule | Result |
| --- | --- | --- |
| Create an object | `CreateMap<S, D>()` | `MapToD`, `MapToDList` or `MapToDArray` |
| Overwrite an existing object | Mutable destination | `MapIntoD` writes mapped properties |
| Fill caller-owned storage | Element map | `MapIntoSpan` checks capacity before writing |
| Apply a partial update | `EnablePatch()` | `PatchD` skips omissions and equal values, then returns a typed mask |
| Parse untrusted fields | `EnableTryMap()` | `TryMapToD` returns a value or ordered errors |
| Select columns in a query | `EnableProjection()` | `ProjectTo` uses a cached expression tree |

[Mapping rules and diagnostics](docs/mapping.md) explain null handling, constructors, reference sharing and how to fix ZMAP errors.

## Boundaries and non-goals

Declare closed type pairs with `CreateMap<S, D>()` and select members with typed expressions. The generator has no reflection fallback, runtime type registration or string-based member selectors. It does not track object identity across a graph or carry a per-call context dictionary.

For two profiles that map the same types, use their named static methods or [separate compositions](docs/mapping.md#isolate-configurations). When upgrading from 0.1.0, **rebuild projects that generate maps**. Typed dispatch and stream mapping require the exact registered destination type.

## Optional integrations

`ZenMapper` works on its own. Install either adapter or combine them in the same application.

| Add to your project | Use it for |
| --- | --- |
| [ZenMapper.ZenValidation](src/ZenMapper.ZenValidation/README.md) with ZenValidation 0.3.0 | Revalidate changed properties and roll back rejected patches. |
| [ZenMapper.Zendiator](src/ZenMapper.Zendiator/README.md) with Zendiator 2.2.0 | Map responses and streams, return typed errors and create messages for committed changes. |

See [validation, response mapping and using both adapters](docs/integrations.md) for registration and examples.

## Object mapper benchmarks on .NET 10 and .NET 11

[.NET 10 results](#net-10) · [.NET 11 results](#net-11) · [Timing variability](docs/performance.md#how-much-do-direct-calls-vary)

ZenMapper mapped 1,000 line items into a new list in **6.93 µs** on .NET 10 and **7.32 µs** on .NET 11 on average. Both runs allocated 64,056 B for the result. Updating an existing order DTO allocated **0 B**.

ZenMapper created the first order DTO in **35.4% less time on .NET 10** and **37.0% less on .NET 11** than ZMapper. ZMapper was the fastest alternative in this direct call test. Warm times were within 3.4% of the lowest mean on both runtimes, with overlapping interquartile ranges.

Each cell shows **mean time / managed bytes allocated** per operation. Lists include the whole batch. A dash means no equivalent measurement. † marks a result indistinguishable from an empty call in at least one run.

- BenchmarkDotNet 0.16.0-preview.2, Release build, Windows 11 x64, Intel Core Ultra 7 258V.
- Warm means use 30 observations per implementation after subtracting the empty call, with 90 for direct M04 and M07.
- The profile selects a parameterless constructor with `ConstructUsing` for mutable DTOs with multiple constructors.
- The direct order DTO tests ran separately. M01 measures repeated calls. M14 averages one call in each of 16 fresh processes, excluding process startup.

The M08 and M09 rows marked `+ validation` used ZenValidation 0.1.0. For new projects, [install ZenValidation 0.3.0](docs/integrations.md#validate-an-invoice) alongside `ZenMapper.ZenValidation`.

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

#### Calls through a scoped `IMapper`

The mapper was resolved from a scope before timing started.

| Workload (.NET 10.0.16) | ZenMapper 0.1.0 | ZMapper 1.3.1 | Mapster 10.0.16 | DeltaMapper 1.6.0 |
| --- | ---: | ---: | ---: | ---: |
| M13 / M01 New order | 8.09 ns / 96 B | 10.89 ns / 96 B | 15.00 ns / 96 B | 12.33 ns / 96 B |
| M13 / M02 Struct | 0.701 ns / 0 B | 3.73 ns / 0 B | 9.35 ns / 0 B | 3.85 ns / 0 B |
| M03 Conversion | 16.64 ns / 96 B | 19.11 ns / 96 B | 20.40 ns / 96 B | — |
| M04 Nested | 9.38 ns / 76 B | 12.82 ns / 76 B | 17.15 ns / 76 B | — |
| M05 10 lines | 66.88 ns / 696 B | 83.69 ns / 696 B | 89.74 ns / 696 B | 641.05 ns / 1,992 B |
| M06 1,000 lines | 6,574.52 ns / 64,056 B | 7,105.78 ns / 64,056 B | 6,919.14 ns / 64,056 B | 54,139.03 ns / 195,408 B |
| M06 1,000 points | 1,325.14 ns / 24,056 B | 2,364.52 ns / 24,056 B | 2,461.00 ns / 24,056 B | 73,170.34 ns / 235,424 B |
| M07 Update | 3.83 ns / 0 B | 5.80 ns / 0 B | 11.07 ns / 0 B | 21.27 ns / 0 B |
| M10 Existing span | 230.61 ns / 0 B | — | — | — |
| M10 New array | 818.63 ns / 24,024 B | 1,642.88 ns / 24,024 B | 1,819.70 ns / 24,024 B | — |
| M11 Derived type | 4.90 ns / 32 B | — | 19.57 ns / 32 B | — |

#### First call with dependency injection

Each of 16 invocations included registration, provider and scope creation, resolution, mapping and disposal.

| Workload (.NET 10.0.16) | ZenMapper 0.1.0 | ZMapper 1.3.1 | Mapster 10.0.16 | DeltaMapper 1.6.0 |
| --- | ---: | ---: | ---: | ---: |
| M14 First scope | 16,438.88 µs / 5,064 B | 19,858.09 µs / 17,240 B | 70,365.12 µs / 271,152 B | 25,914.29 µs / 8,560 B |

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

#### Calls through a scoped `IMapper`

The mapper was resolved from a scope before timing started.

| Workload (.NET 11.0.0) | ZenMapper 0.1.0 | ZMapper 1.3.1 | Mapster 10.0.16 | DeltaMapper 1.6.0 |
| --- | ---: | ---: | ---: | ---: |
| M13 / M01 New order | 10.30 ns / 96 B | 14.58 ns / 96 B | 16.01 ns / 96 B | 11.49 ns / 96 B |
| M13 / M02 Struct | 0.463 ns / 0 B | 3.26 ns / 0 B | 7.80 ns / 0 B | 3.64 ns / 0 B |
| M03 Conversion | 14.68 ns / 96 B | 19.79 ns / 96 B | 23.21 ns / 96 B | — |
| M04 Nested | 10.09 ns / 76 B | 13.31 ns / 76 B | 18.69 ns / 76 B | — |
| M05 10 lines | 69.11 ns / 696 B | 108.63 ns / 696 B | 98.43 ns / 696 B | 708.03 ns / 1,992 B |
| M06 1,000 lines | 7,023.89 ns / 64,056 B | 7,493.09 ns / 64,056 B | 7,222.21 ns / 64,056 B | 55,378.11 ns / 195,408 B |
| M06 1,000 points | 1,243.11 ns / 24,056 B | 2,251.60 ns / 24,056 B | 2,222.86 ns / 24,056 B | 65,774.91 ns / 235,424 B |
| M07 Update | 3.21 ns / 0 B | 7.12 ns / 0 B | 12.06 ns / 0 B | 22.98 ns / 0 B |
| M10 Existing span | 254.74 ns / 0 B | — | — | — |
| M10 New array | 886.70 ns / 24,024 B | 1,662.80 ns / 24,024 B | 1,611.37 ns / 24,024 B | — |
| M11 Derived type | 4.57 ns / 32 B | — | 19.44 ns / 32 B | — |

#### First call with dependency injection

Each of 16 invocations included registration, provider and scope creation, resolution, mapping and disposal.

| Workload (.NET 11.0.0) | ZenMapper 0.1.0 | ZMapper 1.3.1 | Mapster 10.0.16 | DeltaMapper 1.6.0 |
| --- | ---: | ---: | ---: | ---: |
| M14 First scope | 16,041.14 µs / 11,200 B | 19,692.78 µs / 17,008 B | 64,815.13 µs / 266,056 B | 24,975.98 µs / 14,688 B |

[Choosing an API to reduce allocations and reading these results](docs/performance.md) · [MIT license](LICENSE)

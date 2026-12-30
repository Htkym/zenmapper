# ZenMapper — C# object mapping for .NET

[日本語](README.ja.md) · [Documentation index](llms.txt) · [Mapping rules](docs/mapping.md) · [Migrate from AutoMapper](docs/migration.md) · [ZenValidation and Zendiator](docs/integrations.md) · [Performance](#object-mapper-benchmarks-on-net-10-and-net-11)

ZenMapper turns AutoMapper-style `Profile` declarations into typed C# methods for .NET 10 and .NET 11. Call `OrdersMaps.MapToOrderDto(order)` directly or pass the method to LINQ with `orders.Select(OrdersMaps.MapToOrderDto)`. The profile name tells you which rules apply. Generated maps work with Native AOT.

- **Catch accidental copies at build time.** Mark a source property `[MapSensitive]`. An implicit copy fails with `ZMAP0011` until you explicitly map or ignore it. Review the source expression for each destination in `obj/ZenMapperPlan.md`.
- **Keep partial updates reversible.** `PatchValue<T>` distinguishes a missing field from an explicit null. A generated guard can reject an edit and restore the original values. The [two-field rollback](docs/performance.md#patch-and-rollback) allocated **0 B** after warmup.
- **Find the field that failed.** [`TryMap`](docs/mapping.md#handle-invalid-input) returns a path and error code. On [three valid numeric fields](#object-mapper-benchmarks-on-net-10-and-net-11), it processed **4.1×** as many rows per second as handwritten `TryParse` on .NET 10 and **3.4×** on .NET 11. Success and one error each allocated **0 B**.
- **Copy compatible structs in bulk.** The [`Bitwise` strategy](docs/performance.md#reuse-an-output-buffer) uses a single bulk copy for eligible readonly record structs with matching numeric fields. The runtime can use SIMD for the copy. Writing 1,000 points into an existing span allocated **0 B**.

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

If two profiles in the same assembly map the same type pair, [put them in separate compositions](docs/mapping.md#isolate-configurations) to avoid `ZMAP0009`. Then call the static method on the intended profile or use its mapper.

When upgrading from 0.1.0, **rebuild projects that generate maps**. Typed dispatch and stream mapping require the exact registered destination type.

## Optional integrations

`ZenMapper` works on its own. Install either adapter or combine them in the same application.

| Add to your project | Use it for |
| --- | --- |
| [ZenMapper.ZenValidation](src/ZenMapper.ZenValidation/README.md) with ZenValidation 0.3.0 | Revalidate changed properties and roll back rejected patches. |
| [ZenMapper.Zendiator](src/ZenMapper.Zendiator/README.md) with Zendiator 2.2.0 | Map responses and streams, return typed errors and create messages for committed changes. |

See [validation, response mapping and using both adapters](docs/integrations.md) for registration and examples.

## Object mapper benchmarks on .NET 10 and .NET 11

[.NET 10 results](#net-10) · [.NET 11 results](#net-11) · [Timing variability](docs/performance.md#how-much-do-direct-calls-vary)

Mapping 1,000 line items to a new list took **6.15 µs** on .NET 10 and **6.41 µs** on .NET 11 on average. The list and mapped items allocated 64,056 B in both runs. Updating an existing order DTO allocated **0 B**.

ZenMapper had the lowest mean time for the first direct call to create an order DTO (M14). Compared with Mapperly, the next fastest library, it took **32.8% less time on .NET 10** and **36.6% less on .NET 11**. See [how the generator selects a constructor](docs/performance.md#first-call-and-constructor-selection).

Each cell shows **mean time / managed bytes allocated** per operation. Collections include the whole batch. A dash means there was no equivalent measurement. † marks a result indistinguishable from an empty call in at least one run.

- BenchmarkDotNet 0.16.0-preview.2, Release build, Windows 11 x64, Intel Core Ultra 7 258V.
- Warm means use 30 observations after subtracting empty-call overhead. Each pass contributes 15 observations, with the implementation order reversed in the second pass.
- Mutable DTOs with multiple constructors use `ConstructUsing` to select a parameterless constructor. M14 averages the first call in each of 16 fresh processes, excluding process startup.
- The M08 and M09 rows marked `+ validation` use ZenValidation 0.3.0. [Rejected edits and rollback](docs/performance.md#patch-and-rollback) have a separate check.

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

#### Calls through a scoped `IMapper`

The mapper was resolved from a scope before timing started.

| Workload (.NET 10.0.16) | ZenMapper 0.2.0 | ZMapper 1.3.1 | Mapster 10.0.16 | DeltaMapper 1.6.0 |
| --- | ---: | ---: | ---: | ---: |
| M13 / M01 New order | 7.42 ns / 96 B | 10.08 ns / 96 B | 14.36 ns / 96 B | 10.91 ns / 96 B |
| M13 / M02 Struct | 0.444 ns / 0 B | 3.27 ns / 0 B | 7.68 ns / 0 B | 3.71 ns / 0 B |
| M13 / M03 Conversion | 13.68 ns / 96 B | 16.65 ns / 96 B | 19.06 ns / 96 B | — |
| M13 / M04 Nested | 8.53 ns / 76 B | 12.40 ns / 76 B | 17.15 ns / 76 B | — |
| M13 / M05 10 lines | 62.64 ns / 696 B | 72.29 ns / 696 B | 77.08 ns / 696 B | 544.58 ns / 1,992 B |
| M13 / M06 1,000 lines | 8,725.22 ns / 64,056 B | 6,743.63 ns / 64,056 B | 6,571.72 ns / 64,056 B | 49,705.96 ns / 195,408 B |
| M13 / M06 1,000 points | 1,142.85 ns / 24,056 B | 2,135.86 ns / 24,056 B | 2,159.02 ns / 24,056 B | 63,939.74 ns / 235,424 B |
| M13 / M07 Update | 4.44 ns / 0 B | 6.43 ns / 0 B | 11.28 ns / 0 B | 21.53 ns / 0 B |
| M13 / M10 Existing span | 295.36 ns / 0 B | — | — | — |
| M13 / M10 New array | 909.27 ns / 24,024 B | 1,716.45 ns / 24,024 B | 2,135.98 ns / 24,024 B | — |
| M13 / M11 Derived type | 4.38 ns / 32 B | — | 18.65 ns / 32 B | — |

#### First call with dependency injection

Each of 16 invocations included registration, provider and scope creation, resolution, mapping and disposal.

| Workload (.NET 10.0.16) | ZenMapper 0.2.0 | ZMapper 1.3.1 | Mapster 10.0.16 | DeltaMapper 1.6.0 |
| --- | ---: | ---: | ---: | ---: |
| M14 First scope | 15,048.54 µs / 5,064 B | 18,803.65 µs / 17,264 B | 62,935.94 µs / 283,532 B | 23,658.03 µs / 8,560 B |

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

#### Calls through a scoped `IMapper`

The mapper was resolved from a scope before timing started.

| Workload (.NET 11.0.1) | ZenMapper 0.2.0 | ZMapper 1.3.1 | Mapster 10.0.16 | DeltaMapper 1.6.0 |
| --- | ---: | ---: | ---: | ---: |
| M13 / M01 New order | 8.89 ns / 96 B | 12.72 ns / 96 B | 18.50 ns / 96 B | 13.20 ns / 96 B |
| M13 / M02 Struct | 0.605 ns / 0 B | 4.66 ns / 0 B | 9.18 ns / 0 B | 3.87 ns / 0 B |
| M13 / M03 Conversion | 16.91 ns / 96 B | 20.88 ns / 96 B | 35.35 ns / 96 B | — |
| M13 / M04 Nested | 10.39 ns / 76 B | 14.72 ns / 76 B | 20.31 ns / 76 B | — |
| M13 / M05 10 lines | 94.05 ns / 696 B | 108.04 ns / 696 B | 111.76 ns / 696 B | 914.12 ns / 1,992 B |
| M13 / M06 1,000 lines | 9,017.30 ns / 64,056 B | 9,514.29 ns / 64,056 B | 9,549.66 ns / 64,056 B | 60,508.32 ns / 195,408 B |
| M13 / M06 1,000 points | 1,455.33 ns / 24,056 B | 2,758.24 ns / 24,056 B | 2,770.04 ns / 24,056 B | 81,652.58 ns / 235,424 B |
| M13 / M07 Update | 4.47 ns / 0 B | 8.58 ns / 0 B | 14.97 ns / 0 B | 21.86 ns / 0 B |
| M13 / M10 Existing span | 307.83 ns / 0 B | — | — | — |
| M13 / M10 New array | 1,226.39 ns / 24,024 B | 2,325.97 ns / 24,024 B | 2,131.81 ns / 24,024 B | — |
| M13 / M11 Derived type | 5.27 ns / 32 B | — | 22.28 ns / 32 B | — |

#### First call with dependency injection

Each of 16 invocations included registration, provider and scope creation, resolution, mapping and disposal.

| Workload (.NET 11.0.1) | ZenMapper 0.2.0 | ZMapper 1.3.1 | Mapster 10.0.16 | DeltaMapper 1.6.0 |
| --- | ---: | ---: | ---: | ---: |
| M14 First scope | 12,170.88 µs / 5,032 B | 15,305.32 µs / 16,696 B | 50,632.93 µs / 266,152 B | 18,423.03 µs / 8,520 B |

[Choosing an API to reduce allocations and reading these results](docs/performance.md) · [MIT license](LICENSE)

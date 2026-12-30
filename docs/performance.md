# Choosing a ZenMapper API for speed and allocation

Compare mean time and managed bytes per operation on [.NET 10](../README.md#net-10) or [.NET 11](../README.md#net-11).

| Workload | Use | What allocates |
| --- | --- | --- |
| Map a single DTO | A generated `MapToD` method | A new reference-type destination and any new children |
| Update a tracked entity | `MapIntoD` | The original root is reused. Mapping a nested object can still create a child. |
| Process many values | `MapIntoSpan` | The caller supplies the output storage. A value-type map can avoid all per-call allocation. |
| Materialize a collection | `MapToDList` or `MapToDArray` | A new collection and its mapped elements |
| Apply an edit | `PatchD` | Omitted and unchanged fields skip setters. Validators or custom rules can add work. |
| Handle an invalid field | `TryMapToD` | A single error can be returned without allocating. Formatting messages or collecting multiple errors can allocate. |
| Read from EF Core | `ProjectTo` | The provider can select only the required columns. Check the SQL for your provider and model. |

## Reuse an output buffer

With the [order profile](../README.md#map-an-order), the following method fills a caller-owned array. Reuse the same array across batches if the caller has finished reading the previous results.

```csharp
static void ConvertBatch(ReadOnlySpan<Order> orders, Span<OrderDto> output)
{
    OrdersMaps.MapIntoSpan(orders, output);
}
```

This reuses the array. Each reference-type `OrderDto` is still new. To reuse existing DTO instances, call `OrdersMaps.MapIntoOrderDto(order, existingDto)` for each pair. For either approach, account for allocations inside your converters and resolvers.

For the [point types](../benchmarks/ZenMapper.Benchmarks/Models.cs) in M10, ZenMapper recognizes two positional `readonly record struct` declarations with the same primitive numeric fields in the same order. The `Bitwise` strategy emits `MemoryMarshal.Cast<S, D>(source).CopyTo(destination)`. The [.NET 10 implementation of `CopyTo`](https://github.com/dotnet/runtime/blob/release/10.0/src/libraries/System.Private.CoreLib/src/System/ReadOnlySpan.cs#L280-L292) calls `Buffer.Memmove` once. Whether the runtime uses SIMD for the copy depends on the platform and batch size.

The generated array method calls `GC.AllocateUninitializedArray<D>` and fills every element before returning it. In M10, 1,000 points occupied 24,000 bytes. A new array allocated **24,024 B** including overhead. Reusing a span allocated **0 B**.

## Patch and rollback

Use `PatchValue<T>` for fields a caller can omit. An explicit null clears a nullable value. An equal value leaves the setter untouched. The returned mask records which destination members changed.

- **M08** applies an edit that leaves all fields unchanged. **M09** alternates price and quantity. The `+ validation` rows reuse a [prepared bridge](integrations.md#validate-an-invoice) with ZenValidation 0.3.0. It skips an empty mask and checks affected rules for a changed mask. All four paths allocated **0 B** after warmup on both runtimes.
- **Rejected edits** use a separate [integration test](../tests/ZenMapper.Integration.Tests/TransactionalTests.cs). It applies 10,000 valid or unchanged edits and 10,000 invalid two-field edits after warmup. Each rejection restores both original values and returns an empty mask. Together these calls allocated **0 B** on both runtimes.
- A generated guard runs only when the mask has changes. A rejection or exception restores written properties in reverse order. Custom setters, converters and validators can allocate. Restoring a property cannot undo external side effects.

## Parse an import row

The [M12 import](../benchmarks/ZenMapper.Benchmarks/Suites/TryMapBenchmarks.cs) parses an ID, price and quantity and copies the currency. The handwritten version uses invariant `TryParse` calls and the same error representation. The generated method processed **4.1×** the number of valid rows per second on .NET 10 and **3.4×** on .NET 11, based on the ratio of the two mean times. Both inputs, including the one with `?` for the price, allocated **0 B** in the generated method. Parsing a longer string or reporting more errors can change the result.

## First call and constructor selection

The [benchmark profiles](../benchmarks/ZenMapper.Benchmarks/ZenProfile.cs) map the same source into the same DTO. One selects a parameterless constructor with `ConstructUsing`. The other lets the generator choose the constructor. For this DTO, the generator can [verify the constructor assignments at build time](../src/ZenMapper.SourceGenerator/Parsing/SimpleObjectMap.cs). Both methods in the measured binaries call the parameterless constructor, then assign the same eight properties. Both allocate 96 B. If your constructor validates input, preserve that behavior when choosing a profile.

| Runtime | First call with `ConstructUsing` | First call with default selection | Warm with `ConstructUsing` | Warm with default selection |
| --- | ---: | ---: | ---: | ---: |
| .NET 10 | 210.07 µs | 235.47 µs | 6.74 ns | 7.09 ns |
| .NET 11 | 175.91 µs | 198.44 µs | 7.10 ns | 7.54 ns |

Each first-call time is the mean of 16 fresh processes. It includes JIT compilation and initialization during the first map and excludes process startup. The percentages in the [README](../README.md#object-mapper-benchmarks-on-net-10-and-net-11) compare libraries. The two columns for each phase show the same generated construction strategy, so their difference cannot measure the benefit of constructor analysis alone.

## Read the comparison tables

- The [benchmark project](../benchmarks/ZenMapper.Benchmarks) was built with SDK 11.0.100 and run on .NET 10.0.16 and 11.0.1. Both runs used Windows 11 x64 on an Intel Core Ultra 7 258V, workstation GC and the default JIT settings.
- Direct calls use each library's typed API. M13 maps after resolving `IMapper` from a scope. The M14 first-scope measurement includes registration, provider and scope creation, resolution, mapping and disposal. Allocation figures come from BenchmarkDotNet's separate memory measurements. They can differ from a counter taken around the first call in a fresh process.
- Warm benchmarks use six warmup iterations followed by 15 measured iterations per run. BenchmarkDotNet subtracts median empty-call overhead. The second run reverses the order of implementations. All 30 observations per method are retained.
- Lists and arrays include every element. Compare a new array with other new arrays and a caller-owned span with other caller-owned buffers. A dash means there was no equivalent measurement. The handwritten column serves as a reference. AutoMapper runs as an additional output check and is excluded from the comparison.
- BenchmarkDotNet flags the runtime assembly shipped in ZMapper 1.3.1 as non-optimized. ZMapper's generated direct methods compile in the Release benchmark application. Compare direct calls and interface calls separately.
- The `+ validation` rows use `ZenMapper.ZenValidation` 0.2.0 and ZenValidation 0.3.0. The [Zendiator 2.2.0 integration](integrations.md) has separate tests. The mapping timings do not include message dispatch.

## How much do direct calls vary?

Each row compares ZenMapper with the fastest other library by mean time for the same input and runtime. The timings show **median [25th–75th percentile] · sample standard deviation**. The result uses the means in the README. A difference within 5% of the smaller mean with overlapping interquartile ranges counts as a tie. A dagger (†) marks a result too close to the empty call to rank.

### .NET 10

| Operation (.NET 10.0.16) | ZenMapper | Other library | Other timing | Result |
| --- | ---: | --- | ---: | --- |
| New order (ns) | 6.77 [6.58–6.82] · 0.21 | ZMapper | 7.02 [6.81–7.31] · 0.29 | Tie |
| Nested (ns) | 8.98 [7.43–10.62] · 1.60 | Mapster | 8.67 [8.07–9.81] · 0.90 | Tie |
| Update (ns) | 2.22 [2.06–2.57] · 0.27 | Mapo | 2.23 [1.86–2.65] · 0.41 | Tie |
| First call (µs) | 216.70 [201.00–220.65] · 13.76 | Mapperly | 312.85 [297.60–324.82] · 23.16 | ZenMapper |

### .NET 11

| Operation (.NET 11.0.1) | ZenMapper | Other library | Other timing | Result |
| --- | ---: | --- | ---: | --- |
| New order (ns) | 7.03 [6.68–7.46] · 0.46 | Mapster CodeGen | 7.44 [6.89–7.84] · 0.53 | Tie |
| Nested (ns) | 9.31 [8.37–11.50] · 1.74 | Mapperly | 10.84 [8.86–13.56] · 3.10 | ZenMapper |
| Update (ns) | 2.66 [2.46–3.11] · 0.67 | Mapster CodeGen | 2.33 [2.30–2.36] · 0.05 | Mapster CodeGen |
| First call (µs) | 172.15 [161.95–175.90] · 26.78 | Mapperly | 276.25 [247.95–303.77] · 28.16 | ZenMapper |

[Mapping rules](mapping.md) · [Validation and async streams](integrations.md)

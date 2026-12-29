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

## Read the comparison tables

- Direct calls use each library's typed API. Scoped calls measure mapping after the application resolves `IMapper`. The first-call tables include initialization inside the measured call. DI first-call results also include container setup and disposal.
- List and array times cover all elements. Compare a new array with other new arrays, and a caller-owned span with other caller-owned buffers. A dash means there was no equivalent measurement with matching output.
- The benchmark uses `ConstructUsing` to select a parameterless constructor when a mutable DTO has more than one constructor. If your constructor validates input, keep that validation in the mapping path.
- The M08 and M09 rows marked `+ validation` used ZenValidation 0.1.0. The [integration guide](integrations.md#validate-an-invoice) uses ZenValidation 0.2.0.
- Timings depend on the CPU, runtime and input data. A difference within 5% of the faster mean with overlapping interquartile ranges counts as a tie. Results marked † are too close to the empty-call baseline to rank. The handwritten column is a reference.
- ZMapper 1.3.1 includes a runtime assembly marked `DisableOptimizations`. Its generated methods compile in the Release application. Compare direct and interface calls separately.

## How much do direct calls vary?

Overwriting an existing order allocated 0 B and tied for speed on both runtimes. Creating a new order DTO allocated 96 B. ZenMapper had the lowest mean latency on the first direct call on both runtimes.

With the default constructor selection, creating the first order DTO took 247.31 µs on .NET 10 and 237.51 µs on .NET 11. After warmup the means were 7.59 ns and 7.42 ns, respectively. Both configurations allocated 96 B per order.

The new-order and first-call rows come from a separate run of ZenMapper 0.1.0. Each row compares ZenMapper with the fastest alternative for the same input and runtime. Each timing shows **median [25th–75th percentile] · standard deviation**. The result uses the [mean times in the README](../README.md#object-mapper-benchmarks-on-net-10-and-net-11) and the tie rule above. First calls use microseconds. The other rows use nanoseconds.

### .NET 10

| Operation (.NET 10.0.16) | ZenMapper | Other library | Other timing | Result |
| --- | ---: | --- | ---: | --- |
| New order (ns) | 7.54 [7.25–7.65] · 0.22 | Mapster CodeGen | 7.35 [7.22–7.44] · 0.14 | Tie |
| Nested (ns) | 8.47 [8.10–8.69] · 0.43 | Mapster CodeGen | 8.95 [8.83–9.10] · 0.30 | ZenMapper |
| Update (ns) | 2.53 [2.42–2.92] · 0.32 | Mapster CodeGen | 2.51 [2.26–2.89] · 0.32 | Tie |
| First call (µs) | 220.90 [216.90–225.95] · 9.67 | ZMapper | 341.20 [330.25–355.27] · 29.28 | ZenMapper |

### .NET 11

| Operation (.NET 11.0.0) | ZenMapper | Other library | Other timing | Result |
| --- | ---: | --- | ---: | --- |
| New order (ns) | 7.52 [7.43–7.63] · 0.13 | ZMapper | 7.30 [7.11–7.45] · 0.20 | Tie |
| Nested (ns) | 8.66 [8.41–8.99] · 0.40 | ZMapper | 9.14 [8.77–9.43] · 0.45 | Tie |
| Update (ns) | 2.43 [2.25–2.81] · 0.30 | Mapo | 2.35 [2.23–2.75] · 0.26 | Tie |
| First call (µs) | 210.35 [203.57–213.62] · 7.63 | ZMapper | 336.15 [317.57–341.80] · 14.21 | ZenMapper |

[Mapping rules](mapping.md) · [Validation and async streams](integrations.md)

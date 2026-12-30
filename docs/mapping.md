# ZenMapper C# object mapping, partial updates and EF Core projections

ZenMapper generates typed methods for .NET 10 and .NET 11 from an AutoMapper-style `Profile`. Start with the [order DTO example](../README.md#map-an-order) or [migrate an existing AutoMapper profile](migration.md).

[Constructor and member binding](#bind-destination-members) · [Object graphs and IMapper](#control-sharing-and-dispatch) · [PatchValue and JSON](#apply-a-partial-update) · [TryMap and errors](#handle-invalid-input) · [LINQ ProjectTo](#project-a-query) · [ZMAP diagnostics](#resolve-mapping-diagnostics)

## Declare a profile

Put each `CreateMap<S, D>()` chain in the constructor of a concrete, top-level `Profile`. The compiler reads these declarations. The application never needs to instantiate the profile. Use a distinct profile per configuration instead of a runtime branch.

NuGet selects the `net10.0` or `net11.0` runtime assembly for your target framework. Use C# 14 or later in the project that declares the profile.

The generator emits a static class named after the profile with the suffix `Maps`. A profile called `Sales` produces `SalesMaps`. For an `Order` to `OrderDto` declaration, the direct methods include `MapToOrderDto`, `MapToOrderDtoList`, `MapToOrderDtoArray` and `MapIntoSpan`.

For reference sources, you can pass a generated map as a method group, for example `orders.Select(SalesMaps.MapToOrderDto)` with an in-memory `IEnumerable<Order>`. Explicit `in` calls still work. Value-type maps take a readonly reference. Use `MapToOrderDtoList` to materialize a whole list or [project a query](#project-a-query) for EF Core.

## Review what gets copied

Use `[MapSensitive]` on a source field or property to catch accidental copies through a name match or flattened path. For example, adding `Email` to a public DTO would expose an address if a convention copied it. This profile explicitly omits the value.

```csharp
public sealed record Customer(int Id, [property: MapSensitive] string Email);
public sealed class PublicCustomer
{
    public int Id { get; set; }
    public string? Email { get; set; }
}

public sealed class Customers : Profile
{
    public Customers() => CreateMap<Customer, PublicCustomer>()
        .ForMember(d => d.Email, o => o.Ignore());
}
```

Removing `ForMember` triggers `ZMAP0011`. When the recipient is allowed to see the address, explicitly choose `o.MapFrom(s => s.Email)`. Review custom selectors and converters yourself. The diagnostic checks implicit copies. For an existing destination, `Ignore` leaves its previous value intact, so use a new DTO or clear any stale private values before returning it.

Run `dotnet build --no-incremental -p:ZenMapperEmitPlan=true` and inspect `obj/ZenMapperPlan.md`. The first target framework writes this file. Other targets write under their intermediate paths, for example `obj/Release/net11.0/ZenMapperPlan.md`. The report lists source expressions, ignored members, null handling, patch bits and available operations. Keep the report private if expressions include application data.

## Bind destination members

An explicit `ForMember` takes precedence over a matching property or a flattened path. For example, `CustomerAddressCity` can read `source.Customer?.Address?.City`. Use `NullSubstitute` for a constant fallback. An explicit `Ignore` leaves an existing value alone.

```csharp
CreateMap<Order, OrderDto>()
    .ForMember(d => d.Total, o => o.MapFrom(s => s.Price * s.Quantity))
    .ForMember(d => d.City, o =>
    {
        o.MapFrom(s => s.Customer?.Address?.City);
        o.NullSubstitute("Unknown");
    })
    .ForMember(d => d.InternalNote, o => o.Ignore());
```

By default, ZenMapper selects the public constructor with the most parameters that match by name and type. For plain DTOs whose constructor only copies argument values, the generated code can perform the equivalent assignments directly. A constructor that validates or transforms values still runs. Use `ForCtorParam("amount", o => o.MapFrom(s => s.Total))` for a different argument name. It assigns remaining writable members, including `init` and `required` properties, during construction.

On mutable DTOs, `ConstructUsing(static _ => new OrderDto())` selects the parameterless constructor followed by property assignments. Use it only when those assignments preserve the initialization and validation your constructor performs. Use `ConvertUsing` to replace the whole conversion. For scoped services, register each resolver or converter in DI and select its type with `MapFrom<TResolver>()`, `ConvertUsing<TConverter>()` or `TryConvertUsing<TConverter>()`.

`BeforeMap` runs after construction and before mutable assignments. A member's `PreCondition` runs before reading the input. A `Condition` can inspect the resulting candidate and the destination. `AfterMap` runs after assignments. Conditional assignments require mutable properties.

## Map enums and collection members

For distinct enum types, ZenMapper matches field names with ordinal, case-sensitive comparison. Identical names, values and underlying types allow a cast. A cast preserves the numeric value, including unnamed values. For compatible names with different numbers or storage types, the generator emits a switch.

```csharp
public enum Stage { Draft = 1, Sent = 2 }
public enum WireStage : byte { Draft = 10, Sent = 20 }
public sealed record Letter(Stage State);
public sealed record Message(WireStage State);

public sealed class Mail : Profile
{
    public Mail() => CreateMap<Letter, Message>().EnableTryMap();
}
```

`MailMaps.TryMapToMessage(new Letter(Stage.Sent))` returns a message with `WireStage.Sent`. An unknown numeric value gives a conversion error for `State`.

With an ordinary switch map, an unknown value throws `ArgumentOutOfRangeException`. The generator checks these switches before it starts writing members in `MapInto` and `Patch`. Application callbacks can still have side effects.

A switch covers declared values. Use an explicit converter for flag combinations, missing names or ambiguous aliases. A registered `ConvertUsing` for a pair takes precedence over automatic matching. A query can project a matching cast. A switch requires an in-memory map or a provider-compatible conversion expression. Use `TryConvertUsing` for a fallible whole-object converter.

A collection member can target `IEnumerable<T>`, `IReadOnlyCollection<T>` or `ICollection<T>` as well as a list, a list interface or a one-dimensional array. Register the element pair. Converting elements materializes a collection immediately, even when the destination is `IEnumerable<T>`. An assignable collection with the same element type can be shared when no element map or clone is requested.

## Control sharing and dispatch

Same-type references are shared by default. Use `CloneReferences()` for independent copies of supported nested objects and collections. Register a child map for different source and destination types. Break recursive graphs with an explicit `Ignore` or shared reference. Deep mapping does not preserve identity across distinct paths.

Use `Include<Cat, CatDto>()` on a base map to dispatch derived instances. Register the derived pair too. Add `IncludeBase<Animal, AnimalDto>()` to inherit explicit member rules.

`ReverseMap()` handles direct renames and one level of flattening. Supply explicit reverse rules when the original values cannot be recovered. After `ReverseMap()`, `EnableProjection()` applies to the reverse direction. Use `ConstructUsing(...)` for a reverse factory when mapping in memory. A custom factory cannot be projected.

A mapped list owns its storage. [Choose a mapping API](performance.md) based on whether you need new objects, reusable storage or an existing destination.
Keep the input list unchanged during a map. A span destination shorter than the source fails before any write. For overlapping spans of the same type, the loop selects the safe copy direction. If user code throws during a batch, earlier writes can remain visible.

## Apply a partial update

```csharp
public sealed record Edit(PatchValue<string> Note);

public sealed class Ticket
{
    public string? Note { get; set; }
}

public sealed class Tickets : Profile
{
    public Tickets() => CreateMap<Edit, Ticket>().EnablePatch();
}
```

Call `TicketsMaps.PatchTicket(edit, ticket)` and test `result.Contains(TicketMembers.Note)`. The mapper evaluates a computed or virtual getter once. For an init-only auto-property declared on the source type, it reads the value only when the field is present. A missing field skips the getter on the destination. An equal value skips its setter. Strings use ordinal comparison.

| Input | State | Effect on a nullable destination |
| --- | --- | --- |
| `{}` | `Unspecified` | Preserve the current value |
| `{"Note":null}` | `Null` | Clear the value |
| `{"Note":"new"}` | `Value` | Assign only if different |

For a non-nullable value type, explicit null uses the type's default value unless a substitute is configured. Choose a nullable destination when clearing has a separate meaning. Use `JsonIgnoreCondition.WhenWritingDefault` to omit unspecified properties on output. Include the request and its inner value types in the JSON source-generation context. The generator registers closed converters for mapped patch fields. For a custom type used outside a map, call `PatchValueJsonConverterFactory.Register<T>()` before resolving JSON metadata. See the [AOT example](../samples/ZenMapper.AotSmoke/Program.cs).

Bit positions follow public instance properties in base-to-derived declaration order, including ignored and read-only properties. Use generated tokens and avoid persisting raw masks across model revisions. The 16-byte mask stores bits 0 through 127. Any change beyond that range saturates both words. A saturated mask reports `Overflowed` and requests full validation. All 128 tracked properties changing at once produce the same conservative result. In this case `ChangedCount` reports 128 and membership cannot identify the exact changed subset.

For a local business rule, pass a struct implementing `IPatchGuard<Ticket>` by `ref` to `TicketsMaps.PatchTicket(edit, ticket, ref guard)`. The guard sees the updated object and its change mask. If it returns false, the patcher restores the changed values in reverse order and returns an empty result. If the guard throws, the patcher restores the values and propagates the exception. An empty patch skips the guard.

For validation rules, use [PatchAndValidate](integrations.md#validate-an-invoice). Both paths assume setters can restore the old values. A patch cannot undo external side effects or additional mutations made by the guard.

## Handle invalid input

```csharp
public sealed record RawRow(string Number);
public readonly record struct ParsedRow(int Id);

public sealed class Imports : Profile
{
    public Imports() => CreateMap<RawRow, ParsedRow>()
        .ForMember(d => d.Id, o => o.TryParseFrom(s => s.Number, "row.id"))
        .EnableTryMap();
}
```

Call `ImportsMaps.TryMapToParsedRow(row)` and inspect `IsSuccess` or `TryGetValue`. Read `GetError(i)` for the path, code and message. Accessing `Value` on failure throws `MappingException`. Use `ToErrorDictionary()` at the application boundary when you need formatted strings.

Text parsing uses invariant culture, case-sensitive enum parsing, `IParsable<T>` or a public static `bool TryCreate(string, out T)`. Numeric narrowing rejects out-of-range values. Converting a floating-point number to an integer truncates toward zero before the range check. Nullable numbers preserve null for nullable destinations and can use `NullSubstitute`. Supply `ITryTypeConverter<S, D>` for a custom whole-object conversion. User getters and converters remain responsible for exceptions they throw.

Generated maps check fallible conversions before constructing the destination. With `EnablePatch()` and `EnableTryMap()`, `TryPatchD` checks those inputs before the first setter. For a fallible nested object, enable `TryMap` on both pairs. The parent prefixes child error paths. Conditional fallible fields, collections of fallible elements and nested `Include` branches that can fail require an explicit converter. The compiler rejects these combinations before a patch can partially apply.

Use `GetError(i)` on the hot path. Formatting messages, collecting multiple errors and creating a dictionary can allocate.

## Project a query

Enable projection on the map. Both forms use a cached expression.

```csharp
var first = query.ProjectTo<Order, OrderDto, OrderToOrderDtoProjector>();
var second = mapper.ProjectTo<Order, OrderDto>(query);
```

Keep navigation getters pure. Provider translation depends on the database and provider version. Inspect the generated SQL to check the selected columns. Scopes, callbacks, conditions and fallible parsing cannot participate in a projection.

## Isolate configurations

By default, `AppZenMapper` includes the assembly's profiles. Define named partial classes to pick different rules for the same pair.

```csharp
[ZenMapperComposition(typeof(PublicProfile))]
public sealed partial class PublicMapper;

[ZenMapperComposition(typeof(StaffProfile))]
public sealed partial class StaffMapper;
```

Use `PublicMapper.Default` and `StaffMapper.Default` for service-free configurations. DI extensions are named `AddPublicMapper()` and `AddStaffMapper()`. Resolve the concrete mapper when several configurations share a container. The last registration supplies the unqualified `IMapper`.

`IMapper.Map<S, D>` and `MapInto<S, D>` require the exact registered pair. Generic callers that request an unregistered destination get an `InvalidOperationException` before any write.
The generated type implements `ITypedMapper<S, D>` and, for mutable destinations, `ITypedUpdater<S, D>`. Both interfaces are invariant for generated and handwritten mappers. When upgrading from 0.1.0, rebuild assemblies containing generated mappers and use the exact destination type in casts to either interface.
The one-argument type form `Map<D>(object)` selects the source at runtime and can box a value type.

## Find a method for types with the same name

When both `CreateMap<Input, V1.Order>()` and `CreateMap<Input, V2.Order>()` occur in `Orders`, use `OrdersMaps.MapToV1_Order(input)` and `OrdersMaps.MapToV2_Order(input)`. For a collision, the generator includes the qualified type in the method name and converts punctuation to underscores. Closed generic types can also receive distinct names. Check the [mapping plan](#review-what-gets-copied) or completion list for the exact spelling, including any numeric suffix. Typed calls such as `mapper.Map<Input, V2.Order>(input)` use the type pair directly.

## Resolve mapping diagnostics

Set `<ZenMapperEmitPlan>true</ZenMapperEmitPlan>` in the project that declares the profiles to inspect `obj/ZenMapperPlan.md`. For a multi-targeted project, check each framework’s intermediate output directory. The report shows the selected properties, expressions, null handling and copy rules. Treat it as source code because literals can contain sensitive values.

| Diagnostic | Resolution |
| --- | --- |
| ZMAP0001 | Map or explicitly ignore an unbound member |
| ZMAP0002 | Replace dynamic or unsupported profile statements with static chains |
| ZMAP0003 | Supply a compatible constructor, conversion or registered type pair |
| ZMAP0004 | Handle a nullable value before assigning to a non-nullable member |
| ZMAP0005 | Supply an explicit reverse binding |
| ZMAP0006 | Break a recursive mapping cycle |
| ZMAP0007 | Remove a rule with incompatible projection semantics |
| ZMAP0008 | Use a mutable destination or a supported patch configuration |
| ZMAP0009 | Remove a duplicate pair or split the compositions |
| ZMAP0010 | Use patch fields to distinguish omissions from explicit values |
| ZMAP0011 | Ignore a sensitive source or explicitly authorize the transfer with MapFrom |
| ZMAP0012 | Bind every destination member under StrictExplicitMembers |
| ZMAP0013 | Review the [AutoMapper migration](migration.md) action |
| ZMAP0014 | Choose the typed Map overload for a known source |

ZMAP0004 and ZMAP0010 are warnings. ZMAP0013 and ZMAP0014 are informational. Other diagnostics are errors.

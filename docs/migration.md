# Migrate C# profiles from AutoMapper to ZenMapper

ZenMapper reads fluent `CreateMap` rules at compile time. Its Roslyn code fixes migrate a compatible profile (`ZMAP0013`), fill unmapped members with explicit ignores (`ZMAP0001`) and select typed `IMapper.Map` calls (`ZMAP0014`). Review the [generated mapping rules](mapping.md) before switching callers.

Install `ZenMapper` in the project that declares the profile. Keep the AutoMapper reference until you finish reviewing the migration.

## Move the configuration

In a C# editor with Roslyn code fixes, open **Quick Actions** on the profile base type. Choose **Migrate profile to ZenMapper** (`ZMAP0013`). Use **Fix All** to migrate other eligible profiles.

The action changes the base type to `global::ZenMapper.Profile`. It replaces the local AutoMapper import when no remaining code needs it. Files that still use AutoMapper types retain the original import.

```csharp
using ZenMapper;

public sealed class Orders : global::ZenMapper.Profile
{
    public Orders()
    {
        CreateMap<Order, OrderDto>()
            .ForMember(d => d.Number, o => o.MapFrom(s => s.Id))
            .ForMember(d => d.Name, o => o.NullSubstitute("anonymous"))
            .ForMember(d => d.Note, o => o.Ignore());
    }
}
```

The action accepts a concrete, top-level profile with one parameterless constructor and static `CreateMap<S, D>()` chains. It recognizes these forms when their signatures and dependencies are compatible.

| Rule | Supported shape |
| --- | --- |
| `ForMember` | A property selector with `MapFrom`, `NullSubstitute`, `Ignore`, `PreCondition(s => ...)` or `Condition(s => ...)` |
| `ForCtorParam` | A constant parameter name and a compatible `MapFrom` expression |
| `BeforeMap` and `AfterMap` | A synchronous two-parameter lambda |
| `Include` and `IncludeBase` | Two generic arguments and no runtime arguments |
| `ConstructUsing` and `ConvertUsing` | An inline one-parameter expression. Use a whole-object converter on its own. |
| `ReverseMap` | A reversible chain with compatible reverse rules |

Captured state, inaccessible helpers or accessors, context parameters, string-based member selectors and incompatible overloads require manual review. Hooks and expressions run in a separate generated class. Move required logic to an accessible method or supply an explicit service. The action changes the profile declaration. Update callers and DI registration separately.

If `ZMAP0002` identifies a condition or `CreateMap(Type, Type)`, move each fixed set of mappings into its own profile. Use separate `[ZenMapperComposition]` classes and select a mapper at the application boundary.

## Review the generated mappings

Build the consumer project after applying the changes.

- For `ZMAP0001`, map each missing property or choose **Ignore unmapped member**. Inspect the diff before accepting **Fix All**. Required members need an explicit source.
- Keep `ReverseMap()` for reversible transfers. If `ZMAP0005` flags a calculated value, add a reverse rule or remove the reverse mapping.
- Compare null handling and reference sharing with the existing application tests. A missing nested object and an explicit fallback deserve separate cases.

## Enable a missing operation

When a typed mapper call points to one editable map, Quick Actions can add a missing option to that declaration, including a declaration in another file. The fix checks that regeneration produces the requested operation.

| Call or rule | Diagnostic | Suggested addition |
| --- | --- | --- |
| `ProjectTo<S, D>` | `ZMAP0007` | `.EnableProjection()` |
| `Patch<S, D>` | `ZMAP0008` | `.EnablePatch()` |
| `TryMap<S, D>` | `ZMAP0003` | `.EnableTryMap()` |
| `TryParseFrom` on a map without `TryMap` | `ZMAP0002` | `.EnableTryMap()` |

These diagnostic IDs also cover other mistakes. Check the diagnostic text. When a pair is ambiguous or a rule cannot use the operation, review the mapping manually.

## Move callers

Switch service registration and injection to `ZenMapper.IMapper`. Check that the composition registers the source and destination types used at each call site.

For `ZMAP0014`, choose **Use typed `Map<TSource, TDestination>`**. For example, the action changes `mapper.Map<OrderDto>(order)` to `mapper.Map<Order, OrderDto>(order)`. The typed call uses the declared source type. Review derived-type registrations before changing polymorphic calls.

The action leaves untyped `object`, dynamic and anonymous inputs alone. Review global imports, aliases and remaining AutoMapper consumers before removing the package reference. Build and rerun application tests without AutoMapper.

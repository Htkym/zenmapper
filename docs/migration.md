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

Review profiles that have no automatic action. The action accepts top-level profiles with a parameterless constructor, generic `CreateMap` calls and compatible inline member rules. Captured profile state, string-based selectors and custom resolution logic require manual changes.

If `ZMAP0002` identifies a condition or `CreateMap(Type, Type)`, move each fixed set of mappings into its own profile. Use separate `[ZenMapperComposition]` classes and select a mapper at the application boundary.

## Review the generated mappings

Build the consumer project after applying the changes.

- For `ZMAP0001`, map each missing property or choose **Ignore unmapped member**. Inspect the diff before accepting **Fix All**. Required members need an explicit source.
- Keep `ReverseMap()` for reversible transfers. If `ZMAP0005` flags a calculated value, add a reverse rule or remove the reverse mapping.
- Compare null handling and reference sharing with the existing application tests. A missing nested object and an explicit fallback deserve separate cases.

## Move callers

Switch service registration and injection to `ZenMapper.IMapper`. Check that the composition registers the source and destination types used at each call site.

For `ZMAP0014`, choose **Use typed `Map<TSource, TDestination>`**. For example, the action changes `mapper.Map<OrderDto>(order)` to `mapper.Map<Order, OrderDto>(order)`. The typed call uses the declared source type. Review derived-type registrations before changing polymorphic calls.

The action leaves untyped `object`, dynamic and anonymous inputs alone. Review global imports, aliases and remaining AutoMapper consumers before removing the package reference. Build and rerun application tests without AutoMapper.

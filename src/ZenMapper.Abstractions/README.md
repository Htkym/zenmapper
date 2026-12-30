# ZenMapper.Abstractions for .NET DTO and domain projects

Use these C# contracts to share models with a ZenMapper application. The package has no external dependencies. It ships separate assemblies for .NET 10 (`net10.0`) and .NET 11 (`net11.0`).

```sh
dotnet add package ZenMapper.Abstractions --version 0.2.0
```

```csharp
using ZenMapper;

public sealed record EditCustomer(PatchValue<string> Email);
```

`PatchValue<T>` distinguishes an omitted JSON property, an explicit null and a value. `PatchMask<T>` identifies changed properties. `MapResult<T>` returns a value or structured conversion errors.

In 0.2.0, `ITypedMapper<S, D>` and `ITypedUpdater<S, D>` are invariant. Use the exact registered pair. Rebuild generated mappers and update handwritten implementations to use `Map` and `MapInto`.

Reference [ZenMapper](https://github.com/Htkym/zenmapper#install-zenmapper-from-nuget) in the application that generates maps and registers `IMapper`. See [JSON, Native AOT and patch semantics](https://github.com/Htkym/zenmapper/blob/main/docs/mapping.md#apply-a-partial-update).

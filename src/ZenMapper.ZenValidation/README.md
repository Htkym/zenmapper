# ZenMapper.ZenValidation for incremental .NET validation

On .NET 10 and .NET 11, validate source objects before mapping, validate new DTOs or revalidate affected properties after a partial update. With a generated patcher, `PatchAndValidate` restores the original property values when validation fails.

```sh
dotnet add package ZenMapper --version 0.2.0
dotnet add package ZenMapper.ZenValidation --version 0.2.0
dotnet add package ZenValidation --version 0.3.0
```

The adapter depends on `ZenValidation.Abstractions` 0.3.0 and ZenMapper. Install `ZenValidation` to generate validators. Zendiator is optional.

Import `ZenMapper.ZenValidation` to use `ValidateAndMap`, `MapAndValidate` and `PatchAndValidate`. Changing a total also checks rules that depend on that total. Reuse `PatchValidationBridge<T>` for repeated calls with a fixed validator.

[Invoice example and rollback limits](https://github.com/Htkym/zenmapper/blob/main/docs/integrations.md#validate-an-invoice) · [Patch semantics](https://github.com/Htkym/zenmapper/blob/main/docs/mapping.md#apply-a-partial-update)

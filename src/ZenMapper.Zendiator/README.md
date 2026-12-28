# ZenMapper.Zendiator for .NET mediator responses and async streams

Use typed DTO mapping inside a Zendiator request scope or map an `IAsyncEnumerable<T>` one item at a time. The package targets .NET 10 and .NET 11 and uses Zendiator 2.1.0. It works independently of ZenValidation.

```sh
dotnet add package ZenMapper --version 0.1.0
dotnet add package ZenMapper.Zendiator --version 0.1.0
dotnet add package Zendiator --version 2.1.0
```

Register `services.AddZenMapper()` and `services.AddZendiator()`. Import `ZenMapper.Zendiator`. Use `[MapResultTo]` on a request that returns `MappedResponse<TSource, TDestination>`. For async streams call `MapStreamAsync<TSource, TDestination>(mapper, cancellationToken)`. Read `Value` after the mediator completes the request.

To apply mapping to all compatible responses, register `services.AddZendiator(c => c.AddModule<ZenMapperModule>())`. Explicit `[MapResultTo]` routes run the mapping step once.

Use `MapFailed<T>` for a typed conversion failure or `ToCascaded` to create messages only for changed patches. See [error handling and transaction boundaries](https://github.com/Htkym/zenmapper/blob/main/docs/integrations.md#combine-validation-and-mapping).

[Response and stream examples](https://github.com/Htkym/zenmapper/blob/main/docs/integrations.md#map-a-response-or-stream) · [Native AOT sample](https://github.com/Htkym/zenmapper/tree/main/samples/ZenMapper.AotSmoke)

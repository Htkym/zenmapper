# ZenMapper with ZenValidation and Zendiator

For DTO mapping alone, install only `ZenMapper`. On .NET 10 and .NET 11, choose either or both of the following integrations. Add the generator packages directly to the project that declares the profiles, validators or handlers.

| Task | Packages to add alongside `ZenMapper` |
| --- | --- |
| Validate an object or reject an invalid patch | `ZenMapper.ZenValidation` and `ZenValidation` 0.3.0 |
| Map a mediator response or an async stream | `ZenMapper.Zendiator` and `Zendiator` 2.2.0 |

## Validate an invoice

```sh
dotnet add package ZenMapper --version 0.2.0
dotnet add package ZenMapper.ZenValidation --version 0.2.0
dotnet add package ZenValidation --version 0.3.0
```

The adapter uses `ZenValidation.Abstractions` and has no Zendiator dependency. The `ZenValidation` package generates the validator in this example.

Suppose an invoice has a discount of 30. Lowering its total to 20 would invalidate the discount, even though the patch leaves the discount untouched.

```csharp
using ZenMapper;
using ZenValidation;

namespace BillingExample;

public sealed class Invoice
{
    public int Total { get; set; }
    public int Discount { get; set; }
}

public sealed record InvoiceDto(int Total, int Discount);
public readonly record struct InvoicePatch(PatchValue<int> Total, PatchValue<int> Discount = default);

public sealed class Billing : Profile
{
    public Billing()
    {
        CreateMap<Invoice, InvoiceDto>();
        CreateMap<InvoicePatch, Invoice>().EnablePatch();
    }
}

[ZenValidator]
public sealed partial class InvoiceRules : Validator<Invoice>
{
    protected override void DefineRules(RuleBuilder<Invoice> rules)
    {
        rules.For(x => x.Total).GreaterThan(0);
        rules.For(x => x.Discount).LessThanOrEqualTo(x => x.Total);
    }
}
```

In `Program.cs`, inspect both `IsValid` and `HasChanges` before saving.

```csharp
using BillingExample;
using ZenMapper;
using ZenMapper.ZenValidation;

IMapper mapper = AppZenMapper.Default;
var invoice = new Invoice { Total = 100, Discount = 30 };
var result = mapper.PatchAndValidate(new InvoicePatch(20), invoice, InvoiceRules.Instance);

Console.WriteLine((result.IsValid, result.HasChanges, invoice.Total));
```

The output is `(False, False, 100)`. The generated patcher checks the dependent discount rule and restores the invoice on rejection. An unchanged patch skips validation. A patch that exceeds the change mask's capacity requires full validation.

- Use `ValidateAndMap<S, D>` for input validation or `MapAndValidate<S, D>` for output validation. Check `Validation.IsValid` before using the returned value.
- Reuse `new PatchValidationBridge<Invoice>(InvoiceRules.Instance, InvoiceMembers.TryGetMemberName)` for repeated patches with the same validator.
- With a custom mapper, supply both `snapshotFactory` and `restoreSnapshot`. Restoring property values cannot undo arbitrary setter effects. Persist accepted changes in your own transaction.

## Map a response or stream

```sh
dotnet add package ZenMapper --version 0.2.0
dotnet add package ZenMapper.Zendiator --version 0.2.0
dotnet add package Zendiator --version 2.2.0
```

Register `services.AddZenMapper()` and `services.AddZendiator()` in the application. This example works without ZenValidation. In a new project, put the following in `Fetch.cs`.

```csharp
using Zendiator;
using ZenMapper;
using ZenMapper.Zendiator;

namespace OrdersExample;

public sealed record Invoice(int Total, int Discount);
public sealed record InvoiceDto(int Total, int Discount);

public sealed class Billing : Profile
{
    public Billing() => CreateMap<Invoice, InvoiceDto>();
}

[MapResultTo]
public sealed record Fetch(Invoice Invoice) : IRequest<MappedResponse<Invoice, InvoiceDto>>
{
    [Handler]
    public static ValueTask<MappedResponse<Invoice, InvoiceDto>> HandleAsync(Fetch request)
        => new(new MappedResponse<Invoice, InvoiceDto>(request.Invoice));
}
```

In a console app, add `Microsoft.Extensions.DependencyInjection` for your .NET version. ASP.NET Core provides the container. Use this `Program.cs` to map the response in the current request scope.

```csharp
using Microsoft.Extensions.DependencyInjection;
using OrdersExample;
using Zendiator;

var services = new ServiceCollection();
services.AddZenMapper();
services.AddZendiator();
await using var provider = services.BuildServiceProvider(validateScopes: true);
await using var scope = provider.CreateAsyncScope();
var mediator = scope.ServiceProvider.GetRequiredService<IZendiator>();
var response = await mediator.SendAsync(new Fetch(new Invoice(100, 30)));
Console.WriteLine(response.Value.Total);
```

This prints `100`. Accessing `Value` before mapping throws `InvalidOperationException`. To customize the response, implement `IMappedResponse<TSelf>`.

For an `IAsyncEnumerable<Invoice>`, call `rows.MapStreamAsync<Invoice, InvoiceDto>(mapper, cancellationToken)`. The adapter maps one item at a time and forwards cancellation and disposal to the source. The type pair must match a registered mapping exactly. If only `Invoice` to `InvoiceDto` is registered, requesting `Invoice` to `object` throws `InvalidOperationException` on the first item.

With C# 15 and .NET 11, include `MapFailed<TDestination>` from `ZenMapper.Zendiator` in a response union. A `Before` callback can return this case to stop dispatch after a failed `TryMap`. Access `Result` for individual errors or `Errors` for messages grouped by path. The case implements `IValidationErrors`, so `Zendiator.AspNetCore` 2.2.0 returns HTTP 400 with `HttpValidationProblemDetails`.

## Combine validation and mapping

To validate a patch inside a handler, install both adapters and call `PatchAndValidate` as in the invoice example. Check `IsValid` before saving. This path needs no validation middleware.

For request validation before the handler, also install `ZenValidation.Zendiator` 0.3.0. Import `ZenValidation`, `ZenValidation.Zendiator` and `ZenMapper.Zendiator`. Register the modules together in place of the plain `AddZendiator()` call.

```csharp
services.AddZenValidation();
services.AddZendiator(c =>
{
    c.AddModule<ZenValidationModule>();
    c.AddModule<ZenMapperModule>();
});
```

Implement `IValidatedOrThrow` and define a validator for the request to reject invalid input. The mapping module applies to responses implementing `IMappedResponse<TSelf>` and skips routes already marked with `[MapResultTo]`.

### Publish only accepted changes

After a successful patch, call `result.Patch.ToCascaded<TModel, TResponse, TEvent>(in entity, mapper, eventFactory)` to map the response and create a reference event only when the patch changed a property. Use `ToCascadedValue` for a struct event. The four-type overload accepts separate outbox and notification factories.

Save the entity and write the outbox in the same transaction. Supply an `IOutboxSink` and transaction middleware that commits before notifications run. The mapper constructs messages and leaves persistence to the application. Add `Zendiator.PubSub` 2.2.0 and call `c.UsePubSub()` for dynamic subscriptions.

See [C# mapping rules](mapping.md) for partial updates, error handling and dependency injection.

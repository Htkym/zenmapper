#if NET11_0_OR_GREATER
using Microsoft.Extensions.DependencyInjection;
using global::Zendiator;
using ZenMapper.Zendiator;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;

namespace ZenMapper.Integration.Tests;

public sealed record Accepted(int Value);
public union ImportResponse(Accepted, MapFailed<ParsedAmount>);

[Middleware]
public sealed class RejectInvalidAmount
{
    public MapFailed<ParsedAmount>? Before(ImportAmount request)
        => request.Parsed.IsSuccess ? null : new(request.Parsed);
}

[MapPost("/amounts")]
[UseMiddleware<RejectInvalidAmount>]
public sealed record ImportAmount(string Text) : ISyncRequest<ImportResponse>
{
    internal MapResult<ParsedAmount> Parsed { get; } = BillingProfileMaps.TryMapToParsedAmount(new RawAmount(Text));

    [Handler]
    public static ImportResponse Handle(ImportAmount request, List<int> saved)
    {
        var value = request.Parsed.Value.Value;
        saved.Add(value);
        return new Accepted(value);
    }
}

public sealed class ImportTests
{
    [Fact]
    public void MappingFailureStopsDispatchBeforeTheHandler()
    {
        var saved = new List<int>();
        var services = new ServiceCollection();
        DispatchTests.Register(services);
        services.AddSingleton(saved);
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IZendiator>();
        var token = TestContext.Current.CancellationToken;
        var invalid = mediator.Send(new ImportAmount("invalid"), token);
        var failure = Assert.IsType<MapFailed<ParsedAmount>>(invalid.Value);
        Assert.Equal("InvalidAmount", failure.Result.GetError(0).ErrorCode);
        Assert.Same(failure.Errors, failure.Errors);
        Assert.Empty(saved);
        var accepted = mediator.Send(new ImportAmount("23"), token);
        Assert.Equal(new Accepted(23), Assert.IsType<Accepted>(accepted.Value));
        Assert.Equal([23], saved);
    }

    [Fact]
    public async Task FailureCaseSuppliesValidationProblemDetailsAndResponseMetadata()
    {
        var builder = WebApplication.CreateSlimBuilder();
        DispatchTests.Register(builder.Services);
        var saved = new List<int>();
        builder.Services.AddSingleton(saved);
        await using var app = builder.Build();
        app.MapZendiatorEndpoints();
        var route = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().Single(endpoint => endpoint.RoutePattern.RawText == "/amounts");
        var badRequest = route.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Single(m => m.StatusCode == 400);
        Assert.Equal(typeof(HttpValidationProblemDetails), badRequest.Type);
        await using var scope = app.Services.CreateAsyncScope();
        var http = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider,
            RequestAborted = TestContext.Current.CancellationToken
        };
        http.Request.Method = HttpMethods.Post;
        http.Request.ContentType = "application/json";
        using var input = new MemoryStream("""{"text":"invalid"}"""u8.ToArray());
        using var output = new MemoryStream();
        http.Request.Body = input;
        http.Response.Body = output;
        await route.RequestDelegate!(http);
        Assert.Equal(400, http.Response.StatusCode);
        Assert.StartsWith("application/problem+json", http.Response.ContentType, StringComparison.Ordinal);
        using var problem = JsonDocument.Parse(output.ToArray());
        var message = problem.RootElement.GetProperty("errors").GetProperty("Value")[0].GetString();
        Assert.Equal(new ImportAmount("invalid").Parsed.GetError(0).Message, message);
        Assert.Empty(saved);
    }
}
#endif

using System.Text.Json.Serialization;
using DogShelter.Grpc.Adoptions;
using DogShelter.Grpc.Dogs;
using DogShelter.Grpc.Health;
using Grpc.Health.V1;
using Grpc.Net.ClientFactory;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Http.Resilience;
using Platform.Aggregator;
using Platform.ServiceDefaults;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);

builder.Services.AddSingleton<UpstreamResilience>();
builder.Services.AddTransient<GrpcTransportHandler>();
AddUpstream<Adoptions.AdoptionsClient>(UpstreamPolicy.Adoptions);
AddUpstream<DogCatalog.DogCatalogClient>(UpstreamPolicy.Dogs);
AddUpstream<DogHealth.DogHealthClient>(UpstreamPolicy.Health);

var healthChecks = builder.Services.AddHealthChecks();
foreach (var upstream in UpstreamPolicy.All)
{
    var name = $"{upstream.Name}-grpc";
    builder.Services.AddGrpcClient<Health.HealthClient>(name, options => options.Address = upstream.Address);
    healthChecks.Add(new HealthCheckRegistration(name,
        services => new GrpcDependencyHealthCheck(services.GetRequiredService<GrpcClientFactory>(), name),
        HealthStatus.Unhealthy, ["grpc", "ready"], TimeSpan.FromSeconds(3)));
}

if (!string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("redis")))
{
    builder.AddRedisDistributedCache("redis", settings => settings.DisableHealthChecks = true, options =>
    {
        options.AsyncTimeout = 750;
        options.ConnectTimeout = 1000;
        options.ConnectRetry = 0;
        options.BacklogPolicy = BacklogPolicy.FailFast;
    });
    healthChecks.AddRedis(services => services.GetRequiredService<IConnectionMultiplexer>(),
        name: "redis", failureStatus: HealthStatus.Degraded,
        tags: ["cache", "ready"], timeout: TimeSpan.FromSeconds(5));
}

builder.Services.AddSingleton<ApplicationCardCache>();
builder.Services.AddScoped<ApplicationCardService>();

var app = builder.Build();
app.UseCorrelationId();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapDefaultEndpoints();

app.MapGet("/api/aggregator/applications/{id:guid}/full", async (
    Guid id, ApplicationCardService cards, CancellationToken cancellationToken) =>
{
    var result = await cards.GetAsync(id, cancellationToken);
    if (result.Card is not null)
        return Results.Ok(result.Card);

    return Results.Problem(
        statusCode: result.Warning!.Code == "not-found" ? 404 : 503,
        title: result.Warning.Message,
        extensions: new Dictionary<string, object?> { ["warnings"] = new[] { result.Warning } });
});

app.Run();

void AddUpstream<TClient>(UpstreamPolicy policy) where TClient : class
{
    var client = builder.Services.AddGrpcClient<TClient>(policy.Name, options => options.Address = policy.Address);
#pragma warning disable EXTEXP0001 // Replace the default pipeline on this client only.
    client.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
    client.AddHttpMessageHandler<GrpcTransportHandler>();
    client.AddStandardResilienceHandler(policy.ConfigureHttp);
    client.ConfigureChannel(options => options.ServiceConfig = policy.CreateGrpcConfig());
}

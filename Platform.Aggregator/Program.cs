using System.Text.Json.Serialization;
using DogShelter.Grpc.Adoptions;
using DogShelter.Grpc.Dogs;
using DogShelter.Grpc.Health;
using Platform.Aggregator;
using Platform.ServiceDefaults;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);

builder.Services.AddGrpcClient<Adoptions.AdoptionsClient>(client =>
    client.Address = new Uri("http://_grpc.adoptions-api"));
builder.Services.AddGrpcClient<DogCatalog.DogCatalogClient>(client =>
    client.Address = new Uri("http://_grpc.dogs-api"));
builder.Services.AddGrpcClient<DogHealth.DogHealthClient>(client =>
    client.Address = new Uri("http://_grpc.health-api"));

if (!string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("redis")))
    builder.AddRedisDistributedCache("redis", configureOptions: options =>
    {
        options.AsyncTimeout = 750;
        options.ConnectTimeout = 1000;
        options.ConnectRetry = 0;
        options.BacklogPolicy = BacklogPolicy.FailFast;
    });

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

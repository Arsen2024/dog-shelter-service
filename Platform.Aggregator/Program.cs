using System.Text.Json.Serialization;
using Platform.Aggregator;
using Platform.Aggregator.Clients;
using Platform.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);

builder.Services.AddHttpClient<AdoptionsClient>(client =>
    client.BaseAddress = new Uri("https+http://adoptions-api"));
builder.Services.AddHttpClient<DogsClient>(client =>
    client.BaseAddress = new Uri("https+http://dogs-api"));
builder.Services.AddHttpClient<HealthClient>(client =>
    client.BaseAddress = new Uri("https+http://health-api"));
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

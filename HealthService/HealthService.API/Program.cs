using System.Text.Json.Serialization;
using HealthService.API.Grpc;
using HealthService.API.HealthChecks;
using HealthService.API.IntegrationEvents;
using HealthService.API.Metrics;
using HealthService.API.Middleware;
using HealthService.Application;
using HealthService.Application.Abstractions;
using HealthService.Infrastructure;
using HealthService.Infrastructure.Mongo;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using MongoDB.Driver.Core.Extensions.DiagnosticSources;
using Platform.EventBus;
using Platform.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddSingleton<MedicalMetrics>();
builder.Services.AddGrpc(options => options.Interceptors.Add<GrpcRequestInterceptor>());
builder.Services.AddGrpcHealthChecks(options => options.Services.Map("", check => check.Tags.Contains("database")));
if (!string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("messaging")))
{
    builder.AddRabbitMQClient("messaging", settings => settings.DisableTracing = true);
    builder.Services.AddScoped<ICatalogEventHandler, HealthCatalogHandler>();
    builder.Services.AddHostedService<HealthCatalogConsumer>();
}

builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHttpContextAccessor();

// ProblemDetails для всіх помилок + централізований обробник винятків
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// кожен шар реєструє свої залежності методом розширення
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.PostConfigure<MongoDbSettings>(settings =>
{
    if (builder.Configuration.GetConnectionString("HealthDb") is { } connectionString)
        settings.ConnectionString = connectionString;
});
builder.Services.AddSingleton<IMongoClient>(services =>
{
    var options = services.GetRequiredService<IOptions<MongoDbSettings>>().Value;
    var settings = MongoClientSettings.FromConnectionString(options.ConnectionString);
    settings.ClusterConfigurator = cluster => cluster.Subscribe(new DiagnosticsActivityEventSubscriber());
    return new MongoClient(settings);
});
builder.Services.AddHealthChecks().AddCheck<MongoHealthCheck>(
    name: "mongodb", tags: ["database", "ready"], timeout: TimeSpan.FromSeconds(5));

var app = builder.Build();

// перевірка конфігурації AutoMapper при старті
app.Services.AssertMappingConfiguration();

app.UseCorrelationId();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapGet("/ping", () => "HealthService.Version4.0.0");
app.MapDefaultEndpoints();

if (app.Configuration.GetValue("Platform:UseHttpsRedirection", true))
    app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/health"), branch => branch.UseHttpsRedirection());
app.MapControllers();
app.MapGrpcService<HealthGrpcService>();
app.MapGrpcHealthChecksService().AllowAnonymous();

app.Run();

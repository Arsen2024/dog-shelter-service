using AdoptionsService.API.Grpc;
using AdoptionsService.API.Metrics;
using AdoptionsService.API.Middleware;
using AdoptionsService.Application;
using AdoptionsService.Domain.Interfaces;
using Platform.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddSingleton<AdoptionMetrics>();
builder.Services.AddGrpc(options => options.Interceptors.Add<GrpcRequestInterceptor>());
builder.Services.AddGrpcHealthChecks(options => options.Services.Map("", check => check.Tags.Contains("database")));

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHttpContextAccessor();

// ProblemDetails для всіх помилок (400 від DataAnnotations, 404 маршрутів, виняткові ситуації) + traceId
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = ctx =>
        ctx.ProblemDetails.Extensions["traceId"] = ctx.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// Ім'я рядка підключення збігається з ім'ям ресурсу AdoptionsDb в Aspire AppHost.
// Перевизначається змінною оточення ConnectionStrings__AdoptionsDb.
var connectionString = builder.Configuration.GetConnectionString("AdoptionsDb")
    ?? throw new InvalidOperationException("Connection string 'AdoptionsDb' is not configured.");
builder.Services.AddHealthChecks().AddSqlServer(connectionString, name: "adoptions-sql",
    tags: ["database", "ready"], timeout: TimeSpan.FromSeconds(5));

builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddApplication(connectionString);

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

app.MapGet("/ping", () => "AdoptionsService.Version2.0.0");

if (app.Configuration.GetValue("Platform:UseHttpsRedirection", true))
    app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/health"), branch => branch.UseHttpsRedirection());
app.MapDefaultEndpoints();
app.MapControllers();
app.MapGrpcService<AdoptionsGrpcService>();
app.MapGrpcHealthChecksService().AllowAnonymous();

app.Run();

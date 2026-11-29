using DogsService.API.Grpc;
using DogsService.API.Middleware;
using DogsService.Application;
using DogsService.Domain.Interfaces;
using DogsService.Infrastructure.DbContext;
using DogsService.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Platform.ServiceDefaults;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddMetrics();
builder.Services.AddGrpc(options => options.Interceptors.Add<GrpcRequestInterceptor>());

if (!string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("redis")))
    builder.AddRedisDistributedCache("redis", configureOptions: options =>
    {
        options.AsyncTimeout = 750;
        options.ConnectTimeout = 1000;
        options.ConnectRetry = 0;
        options.BacklogPolicy = BacklogPolicy.FailFast;
    });

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHttpContextAccessor();

// ProblemDetails для всіх помилок + централізований обробник винятків
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

var connectionString = builder.Configuration.GetConnectionString("DogsDatabase")
    ?? throw new InvalidOperationException("Connection string 'DogsDatabase' is not configured.");

builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddApplication(connectionString);   // BLL + DAL (DbContext, репозиторії, Unit of Work)

var app = builder.Build();

// перевірка конфігурації AutoMapper при старті
app.Services.AssertMappingConfiguration();

// Міграції + програмний сідінг (довідники — через HasData у міграції).
// Сідінг ідемпотентний і вимикається налаштуванням Seeding:Enabled (в Production — вимкнено).
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

    if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
        await db.Database.MigrateAsync();

    if (app.Configuration.GetValue("Seeding:Enabled", false))
        await DbSeeder.SeedAsync(db, scope.ServiceProvider.GetRequiredService<ILogger<AppDbContext>>());
}

app.UseCorrelationId();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapGet("/ping", () => "DogsService.Version3.0.0");

if (app.Configuration.GetValue("Platform:UseHttpsRedirection", true))
    app.UseHttpsRedirection();
app.MapDefaultEndpoints();
app.MapControllers();
app.MapGrpcService<DogsGrpcService>();

app.Run();

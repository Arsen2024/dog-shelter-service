using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Hosting;

var builder = DistributedApplication.CreateBuilder(args);
var readinessPath = builder.Environment.IsDevelopment() ? "/health" : "/health/ready";

var sqlPassword = builder.AddParameter("sql-password", new GenerateParameterDefault
{
    MinLength = 24,
    MinLower = 1,
    MinUpper = 1,
    MinNumeric = 1,
    MinSpecial = 1
}, secret: true, persist: true);
var sql = builder.AddSqlServer("sql-server", password: sqlPassword).WithDataVolume();
var dogsDb = sql.AddDatabase("DogsDatabase", databaseName: "DogsDb");

var sqlScripts = Path.Combine(AppContext.BaseDirectory, "Sql");
var adoptionsSetup = string.Join(Environment.NewLine,
    new[] { "schema.sql", "procedures.sql", "seed.sql" }
        .Select(file => File.ReadAllText(Path.Combine(sqlScripts, file))));
var adoptionsDb = sql.AddDatabase("AdoptionsDb").WithCreationScript(adoptionsSetup);

#pragma warning disable ASPIREMONGODB001
var mongo = builder.AddMongoDB("mongo").WithImageTag("7").WithDataVolume().WithReplicaSet();
#pragma warning restore ASPIREMONGODB001
var healthDb = mongo.AddDatabase("HealthDb");
var redis = builder.AddRedis("redis").WithDataVolume();
var messagingPassword = builder.AddParameter("messaging-password", new GenerateParameterDefault
{
    MinLength = 24,
    MinLower = 1,
    MinUpper = 1,
    MinNumeric = 1
}, secret: true, persist: true);
var messaging = builder.AddRabbitMQ("messaging", password: messagingPassword)
    .WithDataVolume()
    .WithManagementPlugin(port: 15672);

var dogs = builder.AddProject<Projects.DogsService_API>("dogs-api", options => options.ExcludeLaunchProfile = true)
    .WithRestAndGrpcEndpoints()
    .WithEnvironment("Platform__UseHttpsRedirection", "false")
    .WithReference(dogsDb)
    .WaitFor(dogsDb)
    .WithReference(redis).WaitFor(redis)
    .WithReference(messaging).WaitFor(messaging)
    .WithHttpHealthCheck(readinessPath, endpointName: "http");

var adoptions = builder.AddProject<Projects.AdoptionsService_API>("adoptions-api", options => options.ExcludeLaunchProfile = true)
    .WithRestAndGrpcEndpoints()
    .WithEnvironment("Platform__UseHttpsRedirection", "false")
    .WithReference(adoptionsDb)
    .WaitFor(adoptionsDb)
    .WithReference(messaging).WaitFor(messaging)
    .WithHttpHealthCheck(readinessPath, endpointName: "http");

var health = builder.AddProject<Projects.HealthService_API>("health-api", options => options.ExcludeLaunchProfile = true)
    .WithRestAndGrpcEndpoints()
    .WithEnvironment("Platform__UseHttpsRedirection", "false")
    .WithReference(healthDb)
    .WaitFor(healthDb)
    .WithReference(messaging).WaitFor(messaging)
    .WithHttpHealthCheck(readinessPath, endpointName: "http");

var aggregator = builder.AddProject<Projects.Platform_Aggregator>("aggregator", options => options.ExcludeLaunchProfile = true)
    .WithHttpEndpoint()
    .WithReference(redis).WaitFor(redis)
    .WithReference(adoptions).WaitFor(adoptions)
    .WithReference(dogs).WaitFor(dogs)
    .WithReference(health).WaitFor(health)
    .WithHttpHealthCheck(readinessPath);

var gateway = builder.AddProject<Projects.Platform_ApiGateway>("api-gateway", options => options.ExcludeLaunchProfile = true)
    .WithHttpEndpoint(port: 5000)
    .WithExternalHttpEndpoints()
    .WithReference(adoptions)
    .WithReference(dogs)
    .WithReference(health)
    .WithReference(aggregator).WaitFor(aggregator)
    .WithHttpHealthCheck(readinessPath);

if (builder.ExecutionContext.IsRunMode)
{
    foreach (var project in new[] { dogs, adoptions, health, aggregator, gateway })
    {
        project.WithEnvironment("DOTNET_ENVIRONMENT", builder.Environment.EnvironmentName);
        if (builder.Environment.IsDevelopment())
            project.WithEnvironment("OTEL_METRIC_EXPORT_INTERVAL", "5000");
    }
}

builder.Build().Run();

internal static class ProjectEndpoints
{
    public static IResourceBuilder<ProjectResource> WithRestAndGrpcEndpoints(
        this IResourceBuilder<ProjectResource> project)
    {
        project.WithHttpEndpoint().WithHttpEndpoint(name: "grpc", isProxied: false);
        var http = project.GetEndpoint("http");
        var grpc = project.GetEndpoint("grpc");

        return project
            .WithEnvironment("Kestrel__Endpoints__Rest__Url",
                ReferenceExpression.Create($"http://localhost:{http.Property(EndpointProperty.TargetPort)}"))
            .WithEnvironment("Kestrel__Endpoints__Rest__Protocols", "Http1")
            .WithEnvironment("Kestrel__Endpoints__Grpc__Url",
                ReferenceExpression.Create($"http://localhost:{grpc.Property(EndpointProperty.TargetPort)}"))
            .WithEnvironment("Kestrel__Endpoints__Grpc__Protocols", "Http2");
    }
}

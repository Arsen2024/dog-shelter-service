using System.Diagnostics;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Platform.ApiGateway;
using Platform.ServiceDefaults;
using Yarp.ReverseProxy.Forwarder;
using Yarp.ReverseProxy.Model;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddProblemDetails();
if (builder.Configuration.GetSection("Services:aggregator:http").Exists())
{
    builder.Services.AddHttpClient(GatewayReadinessCheck.ClientName, client =>
        client.BaseAddress = new Uri("http://aggregator"));
    builder.Services.AddHealthChecks().AddCheck<GatewayReadinessCheck>("aggregator",
        tags: ["ready"], timeout: TimeSpan.FromSeconds(7));
}
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddServiceDiscoveryDestinationResolver();

var jwt = builder.Configuration.GetSection("Jwt");
var requireJwt = jwt.GetValue<bool>("Enabled");
if (requireJwt)
{
    var authority = jwt["Authority"];
    var audience = jwt["Audience"];
    if (string.IsNullOrWhiteSpace(authority) || string.IsNullOrWhiteSpace(audience))
        throw new InvalidOperationException("Jwt:Authority and Jwt:Audience are required when JWT is enabled.");

    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
    {
        options.Authority = authority;
        options.Audience = audience;
    });
    builder.Services.AddAuthorization();
}

var app = builder.Build();
app.UseRouting();
app.UseCorrelationId();
app.Use(async (context, next) =>
{
    if (context.Request.Path is { Value: "/health" or "/health/live" or "/alive" })
    {
        await next(context);
        return;
    }

    var route = context.GetEndpoint()?.Metadata.GetMetadata<RouteModel>()?.Config;
    var started = Stopwatch.GetTimestamp();
    try
    {
        await next(context);
    }
    finally
    {
        var status = context.Response.StatusCode;
        if (route is not null && status is 502 or 503 or 504)
        {
            var error = context.Features.Get<IForwarderErrorFeature>()?.Error;
            app.Logger.LogWarning("Destination {ClusterId} unavailable on {RouteId} with {StatusCode} ({ForwarderError})",
                route.ClusterId, route.RouteId, status, error);
        }

        app.Logger.LogInformation("Gateway {Method} {Path} route {RouteId} responded {StatusCode} in {ElapsedMs:F2} ms to {ClientIp}",
            context.Request.Method, context.Request.Path.Value, route?.RouteId, status,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds, context.Connection.RemoteIpAddress);
    }
});
app.UseExceptionHandler();
app.UseStatusCodePages();

if (requireJwt)
{
    app.UseAuthentication();
    app.UseAuthorization();
}

app.MapDefaultEndpoints();
var proxy = app.MapReverseProxy();
if (requireJwt)
    proxy.RequireAuthorization();

app.Run();

using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Serilog.Context;

namespace Platform.ServiceDefaults;

public sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-Id";

    public async Task InvokeAsync(HttpContext context)
    {
        var supplied = context.Request.Headers[HeaderName].FirstOrDefault();
        var correlationId = string.IsNullOrWhiteSpace(supplied) ? Guid.NewGuid().ToString("N") : supplied;

        context.Request.Headers[HeaderName] = correlationId;
        context.Items[HeaderName] = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });
        Activity.Current?.SetTag("correlation.id", correlationId);

        using var scope = LogContext.PushProperty("CorrelationId", correlationId);
        if (context.Request.Path is { Value: "/health" or "/health/live" or "/alive" })
        {
            await next(context);
            return;
        }

        var started = Stopwatch.GetTimestamp();
        logger.LogInformation("Started {Method} {Path}", context.Request.Method, context.Request.Path.Value);
        try
        {
            await next(context);
        }
        finally
        {
            logger.LogInformation("Finished {Method} {Path} with {StatusCode} in {ElapsedMs:F2} ms",
                context.Request.Method, context.Request.Path.Value, context.Response.StatusCode,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }
}

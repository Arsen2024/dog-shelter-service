using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Platform.ApiGateway;

internal sealed class GatewayReadinessCheck(IHttpClientFactory clients) : IHealthCheck
{
    internal const string ClientName = "aggregator-readiness";

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var client = clients.CreateClient(ClientName);
        using var response = await client.GetAsync("/health/ready", cancellationToken);
        if (!response.IsSuccessStatusCode)
            return HealthCheckResult.Unhealthy("Aggregator is not ready.");

        var readiness = await response.Content.ReadFromJsonAsync<Readiness>(cancellationToken);
        return readiness?.Status switch
        {
            "Healthy" => HealthCheckResult.Healthy(),
            "Degraded" => HealthCheckResult.Degraded("Aggregator is operating without an optional dependency."),
            _ => HealthCheckResult.Unhealthy("Aggregator returned an unexpected readiness status.")
        };
    }

    private sealed record Readiness(string Status);
}

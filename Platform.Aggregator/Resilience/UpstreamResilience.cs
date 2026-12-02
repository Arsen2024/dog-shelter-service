using System.Diagnostics;
using Grpc.Core;
using Platform.ServiceDefaults;
using Polly;
using Polly.Timeout;

namespace Platform.Aggregator;

internal sealed class UpstreamResilience(ILoggerFactory loggerFactory)
{
    // This circuit sees the final gRPC status after the channel's native retries.
    private readonly Dictionary<UpstreamPolicy, ResiliencePipeline> _breakers =
        UpstreamPolicy.All.ToDictionary(policy => policy, policy => policy.CreateRpcBreaker(loggerFactory));

    public ValueTask<T> CallAsync<T>(UpstreamPolicy policy,
        Func<DateTime, CancellationToken, AsyncUnaryCall<T>> start, CancellationToken cancellationToken) =>
        _breakers[policy].ExecuteAsync(async token =>
        {
            using var call = start(DateTime.UtcNow + policy.Deadline, token);
            return await call.ResponseAsync;
        }, cancellationToken);
}

internal sealed class GrpcTransportHandler(ILogger<GrpcTransportHandler> logger) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var activity = StartRetryActivity(request);
        try
        {
            return await base.SendAsync(request, cancellationToken);
        }
        catch (TimeoutRejectedException exception) when (!cancellationToken.IsCancellationRequested)
        {
            // A timed-out transport attempt with no gRPC response can be retried by the
            // channel. The channel itself owns the overall RPC deadline.
            throw new RpcException(new Status(StatusCode.Unavailable, "The transport attempt timed out.", exception));
        }
    }

    private Activity? StartRetryActivity(HttpRequestMessage request)
    {
        if (!request.Headers.TryGetValues("grpc-previous-rpc-attempts", out var values) ||
            !int.TryParse(values.FirstOrDefault(), out var previousAttempts))
            return null;

        var activity = BusinessTelemetry.Source.StartActivity("gRPC retry");
        activity?.SetTag("rpc.retry.attempt", previousAttempts + 1);
        activity?.SetTag("rpc.method", request.RequestUri?.AbsolutePath);
        logger.LogWarning("OnRetry: gRPC {RpcMethod} at {Upstream} is on attempt {Attempt}",
            request.RequestUri?.AbsolutePath, request.RequestUri?.Authority, previousAttempts + 1);
        return activity;
    }
}

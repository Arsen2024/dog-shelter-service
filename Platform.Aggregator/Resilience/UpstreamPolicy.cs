using Grpc.Core;
using Grpc.Net.Client.Configuration;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.CircuitBreaker;

namespace Platform.Aggregator;

internal sealed record UpstreamPolicy(
    string Name, string Contract, string[] Methods, int Retries, int BackoffMs,
    double AttemptSeconds, int TotalSeconds, int DeadlineSeconds,
    double FailureRatio, int MinimumThroughput, int SamplingSeconds, int BreakSeconds)
{
    public static readonly UpstreamPolicy Adoptions = new(
        "adoptions-api", "shelter.adoptions.v1.Adoptions", ["GetApplication"], 2, 150,
        1.5, 7, 6, 0.40, 4, 10, 7);
    public static readonly UpstreamPolicy Dogs = new(
        "dogs-api", "shelter.dogs.v1.DogCatalog", ["GetDog", "GetDogsByIds"], 3, 120,
        2, 10, 9, 0.25, 3, 10, 8);
    public static readonly UpstreamPolicy Health = new(
        "health-api", "shelter.health.v1.DogHealth", ["GetMedicalSummary"], 1, 100,
        0.75, 3, 2, 0.60, 4, 8, 6);

    public static IReadOnlyList<UpstreamPolicy> All { get; } = [Adoptions, Dogs, Health];

    public Uri Address => new($"http://_grpc.{Name}");
    public TimeSpan Deadline => TimeSpan.FromSeconds(DeadlineSeconds);

    public ServiceConfig CreateGrpcConfig()
    {
        var method = new MethodConfig
        {
            RetryPolicy = new RetryPolicy
            {
                MaxAttempts = Retries + 1,
                InitialBackoff = TimeSpan.FromMilliseconds(BackoffMs),
                MaxBackoff = TimeSpan.FromMilliseconds(500),
                BackoffMultiplier = 2,
                RetryableStatusCodes = { StatusCode.Unavailable }
            }
        };
        foreach (var name in Methods)
            method.Names.Add(new MethodName { Service = Contract, Method = name });

        return new ServiceConfig { MethodConfigs = { method } };
    }

    public void ConfigureHttp(HttpStandardResilienceOptions options)
    {
        options.Retry.MaxRetryAttempts = Retries;
        options.Retry.Delay = TimeSpan.FromMilliseconds(BackoffMs);
        options.Retry.BackoffType = DelayBackoffType.Exponential;
        options.Retry.UseJitter = true;
        options.Retry.DisableForUnsafeHttpMethods();
        options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(AttemptSeconds);
        options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(TotalSeconds);
        // The RPC breaker owns transport exceptions and gRPC statuses after retries.
        options.CircuitBreaker.ShouldHandle = static args =>
            ValueTask.FromResult(args.Outcome.Result is { } response && (int)response.StatusCode >= 500);
        options.CircuitBreaker.FailureRatio = FailureRatio;
        options.CircuitBreaker.MinimumThroughput = MinimumThroughput;
        options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(SamplingSeconds);
        options.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(BreakSeconds);
    }

    public ResiliencePipeline CreateRpcBreaker(ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger<UpstreamPolicy>();
        return new ResiliencePipelineBuilder { Name = Name }
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<RpcException>(error =>
                    error.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded),
                FailureRatio = FailureRatio,
                MinimumThroughput = MinimumThroughput,
                SamplingDuration = TimeSpan.FromSeconds(SamplingSeconds),
                BreakDuration = TimeSpan.FromSeconds(BreakSeconds),
                OnOpened = _ =>
                {
                    logger.LogWarning("OnOpened: gRPC circuit opened for {UpstreamService} for {BreakSeconds}s", Name, BreakSeconds);
                    return ValueTask.CompletedTask;
                },
                OnHalfOpened = _ =>
                {
                    logger.LogInformation("OnHalfOpened: gRPC circuit probing {UpstreamService}", Name);
                    return ValueTask.CompletedTask;
                },
                OnClosed = _ =>
                {
                    logger.LogInformation("OnClosed: gRPC circuit closed for {UpstreamService}", Name);
                    return ValueTask.CompletedTask;
                }
            })
            .ConfigureTelemetry(loggerFactory)
            .Build();
    }
}

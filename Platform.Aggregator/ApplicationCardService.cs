using System.Diagnostics;
using DogShelter.Grpc.Adoptions;
using DogShelter.Grpc.Dogs;
using DogShelter.Grpc.Health;
using Grpc.Core;
using Platform.ServiceDefaults;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Platform.Aggregator;

internal sealed class ApplicationCardService(
    Adoptions.AdoptionsClient adoptions, DogCatalog.DogCatalogClient dogs, DogHealth.DogHealthClient health,
    ApplicationCardCache cache, ILogger<ApplicationCardService> logger)
{
    private static readonly TimeSpan RpcTimeout = TimeSpan.FromSeconds(3);

    public async Task<(ApplicationCard? Card, UpstreamWarning? Warning)> GetAsync(
        Guid applicationId, CancellationToken cancellationToken)
    {
        using var activity = BusinessTelemetry.Source.StartActivity("Assemble application card");
        activity?.SetTag("application.id", applicationId.ToString());

        var cached = await cache.ReadAsync(applicationId, cancellationToken);
        if (cached is not null)
        {
            activity?.SetTag("cache.result", "hit");
            return (cached, null);
        }

        var adoption = await FetchAsync("adoptions-api", applicationId, null,
            (deadline, token) => adoptions.GetApplicationAsync(
                new GetApplicationRequest { ApplicationId = applicationId.ToString() },
                deadline: deadline, cancellationToken: token), cancellationToken);
        if (adoption.Data is null)
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            return (null, adoption.Warning);
        }

        var dogCards = await Task.WhenAll(adoption.Data.Dogs.Select(dog =>
            GetDogCardAsync(applicationId, dog, cancellationToken)));
        var warnings = dogCards.SelectMany(dog => dog.Warnings).ToArray();
        activity?.SetTag("application.status", adoption.Data.Status);
        activity?.SetTag("application.warnings.count", warnings.Length);
        logger.LogInformation("Assembled application {ApplicationId} with {Status}, {DogCount} dogs and {WarningCount} warnings",
            applicationId, adoption.Data.Status, dogCards.Length, warnings.Length);

        var card = new ApplicationCard(applicationId, adoption.Data.Status, adoption.Data.SubmittedAt.ToDateTime(),
            dogCards.Select(dog => dog.Card).ToArray(), warnings);
        await cache.StoreAsync(card, cancellationToken);
        return (card, null);
    }

    private async Task<(DogOnApplication Card, IEnumerable<UpstreamWarning> Warnings)> GetDogCardAsync(
        Guid applicationId, DogAtSubmission dog, CancellationToken cancellationToken)
    {
        var dogId = Guid.Parse(dog.DogId);
        var catalogTask = FetchAsync("dogs-api", applicationId, dogId,
            (deadline, token) => dogs.GetDogAsync(new GetDogRequest { DogId = dog.DogId },
                deadline: deadline, cancellationToken: token), cancellationToken);
        var healthTask = FetchAsync("health-api", applicationId, dogId,
            (deadline, token) => health.GetMedicalSummaryAsync(new GetMedicalSummaryRequest { DogId = dog.DogId },
                deadline: deadline, cancellationToken: token), cancellationToken);

        await Task.WhenAll(catalogTask, healthTask);
        var catalog = await catalogTask;
        var medical = await healthTask;

        var availability = catalog.Data is { } entry
            ? new DogAvailability(entry.Name, entry.Status, entry.HasBreedName ? entry.BreedName : null,
                entry.WeightHundredthsKg / 100m)
            : null;
        var healthSummary = medical.Data is { } record
            ? new DogHealthSummary(record.HasBloodType ? record.BloodType : null, record.Allergies
                .Select(allergy => new AllergySummary(allergy.Substance, allergy.Severity)).ToArray())
            : null;

        return (new DogOnApplication(dogId, dog.DogName, dog.Priority, availability, healthSummary),
            new[] { catalog.Warning, medical.Warning }.OfType<UpstreamWarning>());
    }

    private async Task<(T? Data, UpstreamWarning? Warning)> FetchAsync<T>(
        string service, Guid applicationId, Guid? dogId,
        Func<DateTime, CancellationToken, AsyncUnaryCall<T>> fetch, CancellationToken cancellationToken) where T : class
    {
        var started = Stopwatch.GetTimestamp();
        var outcome = "cancelled";
        try
        {
            using var call = fetch(DateTime.UtcNow + RpcTimeout, cancellationToken);
            var data = await call.ResponseAsync;
            outcome = "ok";
            return (data, null);
        }
        catch (RpcException exception) when (cancellationToken.IsCancellationRequested &&
            exception.StatusCode == StatusCode.Cancelled)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            exception is RpcException or HttpRequestException or TimeoutRejectedException or BrokenCircuitException
                or OperationCanceledException or IOException)
        {
            outcome = exception switch
            {
                RpcException { StatusCode: StatusCode.NotFound } => "not-found",
                RpcException { StatusCode: StatusCode.DeadlineExceeded } or TimeoutRejectedException => "deadline-exceeded",
                RpcException { StatusCode: StatusCode.Unavailable } => "unavailable",
                _ => "unavailable"
            };

            var message = outcome switch
            {
                "not-found" => $"No matching data was found in {service}.",
                "deadline-exceeded" => $"{service} did not respond before the deadline.",
                _ => $"{service} is temporarily unavailable."
            };
            logger.LogWarning("Upstream {UpstreamService} for application {ApplicationId}, dog {DogId}: {Outcome} ({Status})",
                service, applicationId, dogId, outcome,
                exception is RpcException rpc ? rpc.StatusCode.ToString() : exception.GetType().Name);
            return (null, new UpstreamWarning(service, outcome, message, dogId));
        }
        finally
        {
            logger.LogInformation(
                "Upstream {UpstreamService} for application {ApplicationId}, dog {DogId} finished with {Outcome} in {ElapsedMs:F2} ms",
                service, applicationId, dogId, outcome, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }
}

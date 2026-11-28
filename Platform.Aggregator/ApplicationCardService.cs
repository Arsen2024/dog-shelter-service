using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Platform.Aggregator.Clients;
using Platform.ServiceDefaults;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Platform.Aggregator;

internal sealed class ApplicationCardService(
    AdoptionsClient adoptions, DogsClient dogs, HealthClient health, ILogger<ApplicationCardService> logger)
{
    public async Task<(ApplicationCard? Card, UpstreamWarning? Warning)> GetAsync(
        Guid applicationId, CancellationToken cancellationToken)
    {
        using var activity = BusinessTelemetry.Source.StartActivity("Assemble application card");
        activity?.SetTag("application.id", applicationId.ToString());

        var adoption = await FetchAsync("adoptions-api", applicationId, null,
            token => adoptions.GetApplicationAsync(applicationId, token), cancellationToken);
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

        return (new ApplicationCard(applicationId, adoption.Data.Status, adoption.Data.SubmittedAt,
            dogCards.Select(dog => dog.Card).ToArray(), warnings), null);
    }

    private async Task<(DogOnApplication Card, IEnumerable<UpstreamWarning> Warnings)> GetDogCardAsync(
        Guid applicationId, DogAtSubmission dog, CancellationToken cancellationToken)
    {
        var catalogTask = FetchAsync("dogs-api", applicationId, dog.DogId,
            token => dogs.GetDogAsync(dog.DogId, token), cancellationToken);
        var healthTask = FetchAsync("health-api", applicationId, dog.DogId,
            token => health.GetMedicalRecordAsync(dog.DogId, token), cancellationToken);

        await Task.WhenAll(catalogTask, healthTask);
        var catalog = await catalogTask;
        var medical = await healthTask;

        var availability = catalog.Data is { } entry
            ? new DogAvailability(entry.Name, entry.Status, entry.BreedName, entry.Weight)
            : null;
        var healthSummary = medical.Data is { } record
            ? new DogHealthSummary(record.BloodType, (record.Allergies ?? [])
                .Select(allergy => new AllergySummary(allergy.Substance, allergy.Severity)).ToArray())
            : null;

        return (new DogOnApplication(dog.DogId, dog.DogName, dog.Priority, availability, healthSummary),
            new[] { catalog.Warning, medical.Warning }.OfType<UpstreamWarning>());
    }

    private async Task<(T? Data, UpstreamWarning? Warning)> FetchAsync<T>(
        string service, Guid applicationId, Guid? dogId,
        Func<CancellationToken, Task<T?>> fetch, CancellationToken cancellationToken) where T : class
    {
        var started = Stopwatch.GetTimestamp();
        var outcome = "cancelled";
        try
        {
            var data = await fetch(cancellationToken) ?? throw new JsonException("Empty upstream response.");
            outcome = "ok";
            return (data, null);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
            ex is HttpRequestException or TimeoutRejectedException or BrokenCircuitException
                or OperationCanceledException or JsonException or NotSupportedException or IOException)
        {
            outcome = ex switch
            {
                HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "not-found",
                JsonException or NotSupportedException => "invalid-response",
                _ => "unavailable"
            };

            var message = outcome switch
            {
                "not-found" => $"No matching data was found in {service}.",
                "invalid-response" => $"{service} returned an invalid response.",
                _ => $"{service} is temporarily unavailable."
            };
            logger.LogWarning("Upstream {UpstreamService} for application {ApplicationId}, dog {DogId}: {Outcome} ({ErrorType})",
                service, applicationId, dogId, outcome, ex.GetType().Name);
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

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Platform.Aggregator.Clients;

internal sealed class AdoptionsClient(HttpClient http)
{
    public async Task<AdoptionData?> GetApplicationAsync(Guid id, CancellationToken cancellationToken)
    {
        var application = await http.GetFromJsonAsync<AdoptionData>($"api/applications/{id}", cancellationToken);
        if (application is { Dogs: null })
            throw new JsonException("The application has no dog list.");

        return application;
    }
}

internal sealed record AdoptionData(
    [property: JsonRequired] string Status,
    [property: JsonRequired] DateTime SubmittedAt,
    [property: JsonRequired] DogAtSubmission[] Dogs);

internal sealed record DogAtSubmission(Guid DogId, string DogName, int Priority);

namespace Platform.Aggregator.Clients;

internal sealed class DogsClient(HttpClient http)
{
    public Task<CatalogData?> GetDogAsync(Guid id, CancellationToken cancellationToken) =>
        http.GetFromJsonAsync<CatalogData>($"api/dogs/{id}", cancellationToken);
}

internal sealed record CatalogData(string Name, string Status, string? BreedName, decimal Weight);

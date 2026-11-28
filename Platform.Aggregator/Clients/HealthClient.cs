namespace Platform.Aggregator.Clients;

internal sealed class HealthClient(HttpClient http)
{
    public Task<MedicalData?> GetMedicalRecordAsync(Guid dogId, CancellationToken cancellationToken) =>
        http.GetFromJsonAsync<MedicalData>($"api/medical-records/by-dog/{dogId}", cancellationToken);
}

internal sealed record MedicalData(string? BloodType, KnownAllergy[]? Allergies);

internal sealed record KnownAllergy(string Substance, string Severity);

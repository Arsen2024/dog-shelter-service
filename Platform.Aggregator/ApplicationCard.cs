namespace Platform.Aggregator;

internal sealed record ApplicationCard(
    Guid ApplicationId, string Status, DateTime SubmittedAt,
    IReadOnlyList<DogOnApplication> Dogs, IReadOnlyList<UpstreamWarning> Warnings);

internal sealed record DogOnApplication(
    Guid DogId, string NameAtSubmission, int Priority, DogAvailability? Catalog, DogHealthSummary? Health);

internal sealed record DogAvailability(string Name, string Status, string? Breed, decimal WeightKg);

internal sealed record DogHealthSummary(string? BloodType, IReadOnlyList<AllergySummary> KnownAllergies);

internal sealed record AllergySummary(string Substance, string Severity);

internal sealed record UpstreamWarning(string Service, string Code, string Message, Guid? DogId = null);

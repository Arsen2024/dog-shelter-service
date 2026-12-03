using System.Text.Json;

namespace Platform.EventBus;

public sealed record DogCatalogSnapshot(Guid Id, string Name, string Status, decimal WeightKg);

public abstract record DogCatalogEvent(Guid EventId, DateTimeOffset OccurredAt, string CorrelationId, DogCatalogSnapshot Dog)
{
    public int SchemaVersion { get; init; } = 1;
    public long CatalogVersion { get; init; }
}

public sealed record DogRegistered(Guid EventId, DateTimeOffset OccurredAt, string CorrelationId, DogCatalogSnapshot Dog)
    : DogCatalogEvent(EventId, OccurredAt, CorrelationId, Dog);

public sealed record DogRenamed(Guid EventId, DateTimeOffset OccurredAt, string CorrelationId, DogCatalogSnapshot Dog)
    : DogCatalogEvent(EventId, OccurredAt, CorrelationId, Dog);

public sealed record DogWeightChanged(Guid EventId, DateTimeOffset OccurredAt, string CorrelationId, DogCatalogSnapshot Dog)
    : DogCatalogEvent(EventId, OccurredAt, CorrelationId, Dog);

public sealed record DogStatusChanged(Guid EventId, DateTimeOffset OccurredAt, string CorrelationId, DogCatalogSnapshot Dog)
    : DogCatalogEvent(EventId, OccurredAt, CorrelationId, Dog);

public static class CatalogEventCodec
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Serialize(DogCatalogEvent message) => JsonSerializer.Serialize(message, message.GetType(), Json);

    public static DogCatalogEvent Deserialize(string? type, ReadOnlySpan<byte> body)
    {
        DogCatalogEvent? message = type switch
        {
            nameof(DogRegistered) => JsonSerializer.Deserialize<DogRegistered>(body, Json),
            nameof(DogRenamed) => JsonSerializer.Deserialize<DogRenamed>(body, Json),
            nameof(DogWeightChanged) => JsonSerializer.Deserialize<DogWeightChanged>(body, Json),
            nameof(DogStatusChanged) => JsonSerializer.Deserialize<DogStatusChanged>(body, Json),
            _ => throw new InvalidDataException("Unknown catalog event type.")
        };

        if (message is null || message.SchemaVersion != 1 || message.EventId == Guid.Empty ||
            message.OccurredAt == default || string.IsNullOrWhiteSpace(message.CorrelationId) ||
            message.Dog is not { Id: var dogId, Name.Length: > 0 and <= 100, WeightKg: > 0 } ||
            dogId == Guid.Empty || string.IsNullOrWhiteSpace(message.Dog.Name) ||
            message.Dog.Status is not ("Available" or "Reserved" or "Adopted" or "UnderTreatment"))
            throw new InvalidDataException("Invalid catalog event data or schema version.");

        return message;
    }

    public static string RoutingKey(DogCatalogEvent message) => message switch
    {
        DogRegistered => "dog.registered",
        DogRenamed => "dog.renamed",
        DogWeightChanged => "dog.weight_changed",
        DogStatusChanged => "dog.status_changed",
        _ => throw new InvalidDataException("Unknown catalog event type.")
    };
}

using System.Diagnostics;
using DogsService.Application.Services;
using DogsService.Domain.Entities;
using DogsService.Infrastructure.DbContext;
using Platform.EventBus;
using Platform.ServiceDefaults;

namespace DogsService.API.IntegrationEvents;

internal sealed class DogCatalogOutbox(AppDbContext db, IHttpContextAccessor contexts) : IDogCatalogOutbox
{
    public void Enqueue(DogEntity dog, DogCatalogChange change)
    {
        var eventId = Guid.NewGuid();
        var occurredAt = DateTimeOffset.UtcNow;
        var correlationId = contexts.HttpContext?.Items[CorrelationIdMiddleware.HeaderName]?.ToString()
            ?? eventId.ToString("N");
        var snapshot = new DogCatalogSnapshot(dog.Id, dog.Name, dog.Status.ToString(), dog.Weight);

        DogCatalogEvent message = change switch
        {
            DogCatalogChange.Registered => new DogRegistered(eventId, occurredAt, correlationId, snapshot),
            DogCatalogChange.Renamed => new DogRenamed(eventId, occurredAt, correlationId, snapshot),
            DogCatalogChange.WeightChanged => new DogWeightChanged(eventId, occurredAt, correlationId, snapshot),
            DogCatalogChange.StatusChanged => new DogStatusChanged(eventId, occurredAt, correlationId, snapshot),
            _ => throw new ArgumentOutOfRangeException(nameof(change))
        };

        db.CatalogOutbox.Add(new CatalogOutboxMessage
        {
            EventId = eventId,
            EventType = message.GetType().Name,
            Payload = CatalogEventCodec.Serialize(message),
            TraceParent = Activity.Current?.Id,
            TraceState = Activity.Current?.TraceStateString
        });
    }
}

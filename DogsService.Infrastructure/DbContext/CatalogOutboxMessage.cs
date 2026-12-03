namespace DogsService.Infrastructure.DbContext;

public sealed class CatalogOutboxMessage
{
    public long Id { get; private set; }
    public required Guid EventId { get; init; }
    public required string EventType { get; init; }
    public required string Payload { get; init; }
    public string? TraceParent { get; init; }
    public string? TraceState { get; init; }
}

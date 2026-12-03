using AdoptionsService.Infrastructure.Abstractions;
using Dapper;
using Microsoft.Data.SqlClient;
using Platform.EventBus;
using RabbitMQ.Client;

namespace AdoptionsService.API.IntegrationEvents;

internal sealed class AdoptionsCatalogConsumer(
    IConnection connection, IServiceScopeFactory scopes, ILogger<AdoptionsCatalogConsumer> logger)
    : CatalogConsumer(connection, scopes, logger, CatalogTopology.AdoptionsQueue);

internal sealed class AdoptionsCatalogHandler(
    IUnitOfWork uow, IDbSession session, ILogger<AdoptionsCatalogHandler> logger) : ICatalogEventHandler
{
    public async Task HandleAsync(DogCatalogEvent message, CancellationToken ct)
    {
        bool processed;
        try
        {
            processed = await uow.ExecuteInTransactionAsync(async () =>
            {
                var connection = await session.GetOpenConnectionAsync(ct);
                var eventType = message.GetType().Name;
                var dog = message.Dog;
                var inserted = await connection.ExecuteAsync(new CommandDefinition(
                    """
                    INSERT dbo.ProcessedEvents (EventId, DogId, EventType)
                    SELECT @EventId, @DogId, @EventType
                    WHERE NOT EXISTS (
                        SELECT 1 FROM dbo.ProcessedEvents WITH (UPDLOCK, HOLDLOCK) WHERE EventId = @EventId);
                    """,
                    new { message.EventId, DogId = dog.Id, EventType = eventType }, session.Transaction,
                    cancellationToken: ct));
                if (inserted == 0)
                    return false;

                await connection.ExecuteAsync(new CommandDefinition(
                    """
                    MERGE dbo.Dogs WITH (HOLDLOCK) AS target
                    USING (SELECT @Id AS Id) AS source ON target.Id = source.Id
                    WHEN MATCHED AND target.CatalogVersion < @CatalogVersion THEN
                        UPDATE SET Name = @Name, Status = @Status, WeightKg = @WeightKg,
                            SyncedAt = SYSUTCDATETIME(), CatalogVersion = @CatalogVersion
                    WHEN NOT MATCHED THEN
                        INSERT (Id, Name, Status, WeightKg, CatalogVersion)
                        VALUES (@Id, @Name, @Status, @WeightKg, @CatalogVersion);
                    """,
                    new { dog.Id, dog.Name, dog.Status, dog.WeightKg, message.CatalogVersion },
                    session.Transaction, cancellationToken: ct));
                return true;
            }, ct: ct);
        }
        catch (SqlException exception) when (exception.IsTransient || exception.Number is -2 or 53 or 1205 or 10060 or 10061)
        {
            throw new TransientEventException(exception);
        }

        if (!processed)
            logger.LogInformation("Ignored duplicate {EventType} {EventId} for dog {DogId}, correlation {CorrelationId}",
                message.GetType().Name, message.EventId, message.Dog.Id, message.CorrelationId);
    }
}

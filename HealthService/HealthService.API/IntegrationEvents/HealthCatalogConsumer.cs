using HealthService.Infrastructure.Mongo;
using MongoDB.Bson;
using MongoDB.Driver;
using Platform.EventBus;
using RabbitMQ.Client;

namespace HealthService.API.IntegrationEvents;

internal sealed class HealthCatalogConsumer(
    IConnection connection, IServiceScopeFactory scopes, ILogger<HealthCatalogConsumer> logger)
    : CatalogConsumer(connection, scopes, logger, CatalogTopology.HealthQueue);

internal sealed class HealthCatalogHandler(MongoDbContext mongo, ILogger<HealthCatalogHandler> logger) : ICatalogEventHandler
{
    public async Task HandleAsync(DogCatalogEvent message, CancellationToken ct)
    {
        if (message is not DogRenamed renamed)
            return;

        try
        {
            using var session = await mongo.Client.StartSessionAsync(cancellationToken: ct);
            await session.WithTransactionAsync(async (transaction, token) =>
            {
                await mongo.Raw("processedEvents").InsertOneAsync(transaction, new BsonDocument
                {
                    ["_id"] = renamed.EventId.ToString(),
                    ["eventType"] = nameof(DogRenamed),
                    ["dogId"] = renamed.Dog.Id.ToString(),
                    ["processedAt"] = DateTime.UtcNow
                }, cancellationToken: token);

                var filters = Builders<BsonDocument>.Filter;
                var filter = filters.Eq("dogId", renamed.Dog.Id.ToString()) &
                    (filters.Exists("catalogVersion", false) | filters.Lt("catalogVersion", renamed.CatalogVersion));
                var update = Builders<BsonDocument>.Update
                    .Set("dogName", renamed.Dog.Name)
                    .Set("catalogVersion", renamed.CatalogVersion)
                    .Inc("version", 1);
                foreach (var collection in new[] { CollectionNames.MedicalRecords, CollectionNames.Vaccinations, CollectionNames.VeterinaryVisits })
                    await mongo.Raw(collection).UpdateManyAsync(transaction, filter, update, cancellationToken: token);
                return true;
            }, new TransactionOptions(writeConcern: WriteConcern.WMajority), ct);
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            logger.LogInformation("Ignored duplicate {EventType} {EventId} for dog {DogId}, correlation {CorrelationId}",
                nameof(DogRenamed), renamed.EventId, renamed.Dog.Id, renamed.CorrelationId);
        }
        catch (MongoException exception) when (exception is MongoConnectionException or MongoExecutionTimeoutException
            or MongoNotPrimaryException or MongoNodeIsRecoveringException ||
            exception.HasErrorLabel("TransientTransactionError") || exception.HasErrorLabel("UnknownTransactionCommitResult"))
        {
            throw new TransientEventException(exception);
        }
    }
}

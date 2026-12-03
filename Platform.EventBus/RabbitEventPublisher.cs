using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace Platform.EventBus;

public interface IEventPublisher
{
    Task PublishAsync(DogCatalogEvent message, ActivityContext parent, CancellationToken ct);
}

public sealed class RabbitEventPublisher(IConnection connection, ILogger<RabbitEventPublisher> logger)
    : IEventPublisher, IAsyncDisposable
{
    private readonly SemaphoreSlim _publishing = new(1);
    private IChannel? _channel;

    public async Task PublishAsync(DogCatalogEvent message, ActivityContext parent, CancellationToken ct)
    {
        var eventType = message.GetType().Name;
        var routingKey = CatalogEventCodec.RoutingKey(message);
        using var activity = MessagingTelemetry.Start($"Publish {eventType}", ActivityKind.Producer,
            parent, CatalogTopology.Exchange, message.EventId.ToString());
        activity?.SetTag("messaging.rabbitmq.destination.routing_key", routingKey);

        var headers = new Dictionary<string, object?>
        {
            [MessagingTelemetry.CorrelationHeader] = Encoding.UTF8.GetBytes(message.CorrelationId)
        };
        MessagingTelemetry.Inject(activity?.Context ?? parent, headers);

        var properties = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json",
            MessageId = message.EventId.ToString(),
            Type = eventType,
            Headers = headers
        };

        await _publishing.WaitAsync(ct);
        try
        {
            if (_channel is not { IsOpen: true })
            {
                if (_channel is not null)
                    await _channel.DisposeAsync();
                _channel = await connection.CreateChannelAsync(
                    new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), ct);
                await CatalogTopology.DeclareAsync(_channel, ct);
            }

            await _channel.BasicPublishAsync(CatalogTopology.Exchange, routingKey, mandatory: true,
                properties, Encoding.UTF8.GetBytes(CatalogEventCodec.Serialize(message)), ct);
            logger.LogInformation("Published {EventType} {EventId} for dog {DogId} with correlation {CorrelationId}",
                eventType, message.EventId, message.Dog.Id, message.CorrelationId);
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
            throw;
        }
        finally
        {
            _publishing.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null)
            await _channel.DisposeAsync();
        _publishing.Dispose();
    }
}

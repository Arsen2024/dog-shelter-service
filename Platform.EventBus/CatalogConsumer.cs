using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Platform.EventBus;

public interface ICatalogEventHandler
{
    Task HandleAsync(DogCatalogEvent message, CancellationToken ct);
}

public sealed class TransientEventException(Exception cause)
    : Exception("The catalog projection dependency is temporarily unavailable.", cause);

public abstract class CatalogConsumer(
    IConnection connection, IServiceScopeFactory scopes, ILogger logger, string queue) : BackgroundService
{
    private const int MaxRetries = 3;
    private const string RetryHeader = "x-retry-count";
    private static readonly TimeSpan DatabaseTimeout = TimeSpan.FromSeconds(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SubscribeAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Reconnecting catalog consumer for {Queue}", queue);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }

    private async Task SubscribeAsync(CancellationToken stoppingToken)
    {
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            stoppingToken);
        await CatalogTopology.DeclareAsync(channel, stoppingToken);
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 10, global: false, cancellationToken: stoppingToken);

        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var consumer = new AsyncEventingBasicConsumer(channel);
        channel.ChannelShutdownAsync += (_, reason) =>
        {
            closed.TrySetException(new InvalidOperationException($"RabbitMQ channel closed ({reason.ReplyCode})."));
            return Task.CompletedTask;
        };
        consumer.UnregisteredAsync += (_, _) =>
        {
            closed.TrySetResult();
            return Task.CompletedTask;
        };
        consumer.ReceivedAsync += async (_, delivery) =>
        {
            try
            {
                await ProcessAsync(channel, delivery, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {

            }
            catch (Exception exception)
            {
                closed.TrySetException(exception);
            }
        };

        await channel.BasicConsumeAsync(queue, autoAck: false, consumer, stoppingToken);
        logger.LogInformation("Listening for catalog events on {Queue}", queue);
        await closed.Task.WaitAsync(stoppingToken);
    }

    private async Task ProcessAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken stoppingToken)
    {
        var properties = delivery.BasicProperties;
        var parent = MessagingTelemetry.Extract(properties.Headers);
        var correlation = MessagingTelemetry.ReadHeader(properties.Headers, MessagingTelemetry.CorrelationHeader);
        var retry = ReadRetryCount(properties.Headers);
        using var activity = MessagingTelemetry.Start($"Consume {properties.Type ?? "catalog event"}",
            ActivityKind.Consumer, parent, queue, properties.MessageId);
        activity?.SetTag("messaging.rabbitmq.destination.routing_key", delivery.RoutingKey);
        activity?.SetTag("messaging.message.retry_count", retry);
        activity?.SetTag("correlation.id", correlation);

        Guid? dogId = null;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        deadline.CancelAfter(DatabaseTimeout);
        try
        {
            var message = CatalogEventCodec.Deserialize(properties.Type, delivery.Body.Span);
            dogId = message.Dog.Id;
            if (message.CatalogVersion <= 0 || !Guid.TryParse(properties.MessageId, out var eventId) ||
                eventId != message.EventId || message.CorrelationId != correlation ||
                properties.ContentType != "application/json")
                throw new InvalidDataException("Missing or inconsistent catalog event metadata.");

            logger.LogInformation("Processing {EventType} {EventId} for dog {DogId} on {Queue}, retry {RetryCount}, correlation {CorrelationId}",
                properties.Type, message.EventId, dogId, queue, retry, correlation);
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ICatalogEventHandler>().HandleAsync(message, deadline.Token);
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
            logger.LogWarning(exception, "Sending invalid {EventType} {EventId} for dog {DogId} on {Queue} to DLQ, correlation {CorrelationId}",
                properties.Type, properties.MessageId, dogId, queue, correlation);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false, stoppingToken);
            return;
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
            var transient = exception is TransientEventException or TimeoutException ||
                exception is OperationCanceledException && deadline.IsCancellationRequested;
            if (transient && retry < MaxRetries)
            {
                logger.LogWarning(exception, "Retrying {EventType} {EventId} for dog {DogId} on {Queue}, retry {RetryCount}, correlation {CorrelationId}",
                    properties.Type, properties.MessageId, dogId, queue, retry + 1, correlation);
                await Task.Delay(TimeSpan.FromMilliseconds(400 * (1 << retry)), stoppingToken);
                await PublishRetryAsync(channel, delivery, retry + 1, stoppingToken);
                await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
                return;
            }

            logger.LogError(exception, "Sending {EventType} {EventId} for dog {DogId} on {Queue} to DLQ after {RetryCount} retries, correlation {CorrelationId}",
                properties.Type, properties.MessageId, dogId, queue, retry, correlation);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false, stoppingToken);
            return;
        }

        await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
    }

    private async Task PublishRetryAsync(
        IChannel channel, BasicDeliverEventArgs delivery, int retry, CancellationToken stoppingToken)
    {
        var properties = new BasicProperties(delivery.BasicProperties)
        {
            Persistent = true,
            Headers = delivery.BasicProperties.Headers is { } headers
                ? new Dictionary<string, object?>(headers)
                : new Dictionary<string, object?>()
        };
        properties.Headers[RetryHeader] = retry;
        await channel.BasicPublishAsync(string.Empty, queue, mandatory: true, properties, delivery.Body, stoppingToken);
    }

    private static int ReadRetryCount(IDictionary<string, object?>? headers) =>
        headers?.TryGetValue(RetryHeader, out var count) is true && count is int retries
            ? Math.Clamp(retries, 0, MaxRetries)
            : 0;
}

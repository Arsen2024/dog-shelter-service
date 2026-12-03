using RabbitMQ.Client;

namespace Platform.EventBus;

public static class CatalogTopology
{
    public const string Exchange = "catalog-events";
    public const string DeadLetterExchange = "catalog-events.dlx";
    public const string AdoptionsQueue = "adoptions.catalog-sync";
    public const string HealthQueue = "health.catalog-sync";

    public static async Task DeclareAsync(IChannel channel, CancellationToken ct)
    {
        await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Topic, durable: true, cancellationToken: ct);
        await channel.ExchangeDeclareAsync(DeadLetterExchange, ExchangeType.Direct, durable: true, cancellationToken: ct);

        foreach (var queue in new[] { AdoptionsQueue, HealthQueue })
        {
            var deadLetterQueue = $"{queue}.dlq";
            await channel.QueueDeclareAsync(deadLetterQueue, durable: true, exclusive: false, autoDelete: false,
                cancellationToken: ct);
            await channel.QueueBindAsync(deadLetterQueue, DeadLetterExchange, queue, cancellationToken: ct);

            await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false,
                arguments: new Dictionary<string, object?>
                {
                    ["x-queue-type"] = "quorum",
                    ["x-dead-letter-exchange"] = DeadLetterExchange,
                    ["x-dead-letter-routing-key"] = queue,
                    ["x-dead-letter-strategy"] = "at-least-once",
                    ["x-overflow"] = "reject-publish"
                }, cancellationToken: ct);
            await channel.QueueBindAsync(queue, Exchange, "dog.*", cancellationToken: ct);
        }
    }
}

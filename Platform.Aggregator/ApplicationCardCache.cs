using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;

namespace Platform.Aggregator;

internal sealed class ApplicationCardCache(ILogger<ApplicationCardCache> logger, IDistributedCache? redis = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(45);

    public async Task<ApplicationCard?> ReadAsync(Guid applicationId, CancellationToken ct)
    {
        if (redis is null)
            return null;

        try
        {
            var bytes = await redis.GetAsync(Key(applicationId), ct);
            var card = bytes is null ? null : JsonSerializer.Deserialize<ApplicationCard>(bytes, JsonOptions);
            logger.LogDebug("Application card cache {CacheResult} for {ApplicationId}",
                card is null ? "miss" : "hit", applicationId);
            return card;
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException or JsonException)
        {
            logger.LogWarning("Application card cache read failed for {ApplicationId} with {ErrorType}. Loading over gRPC",
                applicationId, exception.GetType().Name);
            return null;
        }
    }

    public async Task StoreAsync(ApplicationCard card, CancellationToken ct)
    {
        if (redis is null || card.Warnings.Count > 0)
            return;

        try
        {
            await redis.SetAsync(Key(card.ApplicationId), JsonSerializer.SerializeToUtf8Bytes(card, JsonOptions),
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = Ttl }, ct);
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            logger.LogWarning("Application card cache fill failed for {ApplicationId} with {ErrorType}",
                card.ApplicationId, exception.GetType().Name);
        }
    }

    private static string Key(Guid applicationId) => $"aggregator:application-card:{applicationId:N}";
}

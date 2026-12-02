using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using DogsService.Application.DTOs;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace DogsService.Application.Caching;

public sealed class DogCache
{
    private const string ListKey = "dogs:list:default";
    private const string BreedsKey = "dogs:reference:breeds";
    private static readonly ActivitySource Activities = new("DogShelter.Cache");
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly CacheLifetime DogLifetime = new(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(20));
    private static readonly CacheLifetime ListLifetime = new(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(3));
    private static readonly CacheLifetime BreedsLifetime = new(TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10));

    private readonly IMemoryCache _memory;
    private readonly IDistributedCache? _redis;
    private readonly ILogger<DogCache> _logger;
    private readonly Counter<long> _hits;
    private readonly Counter<long> _misses;
    private readonly SemaphoreSlim _listGate = new(1);
    private readonly SemaphoreSlim[] _entryGates = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1)).ToArray();
    private readonly ConcurrentDictionary<string, byte> _pendingRedisInvalidations = new();

    public DogCache(IMemoryCache memory, IMeterFactory meterFactory, ILogger<DogCache> logger, IDistributedCache? redis = null)
    {
        _memory = memory;
        _logger = logger;
        _redis = redis;
        var meter = meterFactory.Create("DogShelter.Cache");
        _hits = meter.CreateCounter<long>("cache.hits", description: "Successful cache reads");
        _misses = meter.CreateCounter<long>("cache.misses", description: "Cache reads without a usable entry");
    }

    public Task<DogDetailsDto> GetDogAsync(Guid id, Func<CancellationToken, Task<DogDetailsDto>> load, CancellationToken ct) =>
        GetAsync(DogKey(id), "dog", DogLifetime, load, ct);

    public Task<PagedResult<DogDto>> GetListAsync(
        Func<CancellationToken, Task<PagedResult<DogDto>>> load, CancellationToken ct) =>
        GetAsync(ListKey, "list", ListLifetime, load, ct);

    public Task<List<BreedDto>> GetBreedsAsync(Func<CancellationToken, Task<List<BreedDto>>> load, CancellationToken ct) =>
        GetAsync(BreedsKey, "breeds", BreedsLifetime, load, ct);

    public async Task SaveChangeAsync(Guid id, string operation, Func<CancellationToken, Task> save, CancellationToken ct)
    {
        var key = DogKey(id);
        var dogGate = Gate(key);
        await dogGate.WaitAsync(ct);
        try
        {
            await _listGate.WaitAsync(ct);
            try
            {
                await save(ct);
                using var activity = Activities.StartActivity("Invalidate catalog cache");
                activity?.SetTag("cache.operation", operation);
                _memory.Remove(key);
                _memory.Remove(ListKey);
                await Task.WhenAll(RemoveRedisAsync(key), RemoveRedisAsync(ListKey));
                _logger.LogInformation("Invalidated dog and list cache after {Operation} for {DogId}", operation, id);
            }
            finally
            {
                _listGate.Release();
            }
        }
        finally
        {
            dogGate.Release();
        }
    }

    private async Task<T> GetAsync<T>(string key, string kind, CacheLifetime lifetime,
        Func<CancellationToken, Task<T>> load, CancellationToken ct) where T : class
    {
        using var activity = Activities.StartActivity("Read catalog cache");
        activity?.SetTag("cache.kind", kind);

        if (_memory.TryGetValue<T>(key, out var cached) && cached is not null)
        {
            RecordLookup("L1", kind, true, activity);
            return cached;
        }

        var gate = Gate(key);
        await gate.WaitAsync(ct);
        try
        {
            if (_memory.TryGetValue<T>(key, out cached) && cached is not null)
            {
                RecordLookup("L1", kind, true, activity);
                return cached;
            }

            RecordLookup("L1", kind, false, activity);
            if (_redis is not null)
            {
                // A previous write may have committed while Redis was unavailable.
                if (_pendingRedisInvalidations.ContainsKey(key))
                    await RemoveRedisAsync(key);

                cached = _pendingRedisInvalidations.ContainsKey(key) ? null : await ReadRedisAsync<T>(key, ct);
                RecordLookup("L2", kind, cached is not null, activity);
                if (cached is not null)
                {
                    SetMemory(key, cached, lifetime);
                    return cached;
                }
            }

            var value = await load(ct);
            if (_redis is not null && !_pendingRedisInvalidations.ContainsKey(key))
                await WriteRedisAsync(key, value, lifetime.RedisTtl, ct);

            SetMemory(key, value, lifetime);
            return value;
        }
        finally
        {
            gate.Release();
        }
    }

    private void SetMemory<T>(string key, T value, CacheLifetime lifetime) where T : class =>
        _memory.Set(key, value, new MemoryCacheEntryOptions
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow = lifetime.MemoryTtl,
            SlidingExpiration = lifetime.SlidingTtl
        });

    private async Task<T?> ReadRedisAsync<T>(string key, CancellationToken ct) where T : class
    {
        try
        {
            var bytes = await _redis!.GetAsync(key, ct);
            return bytes is null ? null : JsonSerializer.Deserialize<T>(bytes, JsonOptions);
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException or JsonException)
        {
            _logger.LogWarning("Redis read failed for {CacheKey} with {ErrorType}. Loading from the database",
                key, exception.GetType().Name);
            return null;
        }
    }

    private async Task WriteRedisAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct)
    {
        try
        {
            await _redis!.SetAsync(key, JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions),
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = ttl }, ct);
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            _logger.LogWarning("Redis fill failed for {CacheKey} with {ErrorType}", key, exception.GetType().Name);
        }
    }

    private async Task RemoveRedisAsync(string key)
    {
        if (_redis is null)
            return;

        try
        {
            // Once SQL has committed, finish invalidation even if the caller disconnects.
            await _redis.RemoveAsync(key, CancellationToken.None);
            _pendingRedisInvalidations.TryRemove(key, out _);
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            _pendingRedisInvalidations.TryAdd(key, 0);
            _logger.LogWarning("Redis invalidation deferred for {CacheKey} after {ErrorType}", key, exception.GetType().Name);
        }
    }

    private void RecordLookup(string level, string kind, bool hit, Activity? activity)
    {
        var result = hit ? "hit" : "miss";
        activity?.SetTag("cache.level", level);
        activity?.SetTag("cache.result", result);
        (hit ? _hits : _misses).Add(1, new KeyValuePair<string, object?>("cache.level", level));
        _logger.LogDebug("Cache {CacheResult} at {CacheLevel} for {CacheKind}", result, level, kind);
    }

    private SemaphoreSlim Gate(string key) => key == ListKey
        ? _listGate
        : _entryGates[(uint)StringComparer.Ordinal.GetHashCode(key) % _entryGates.Length];

    private static string DogKey(Guid id) => $"dogs:dog:{id:N}";

    private sealed record CacheLifetime(TimeSpan MemoryTtl, TimeSpan RedisTtl, TimeSpan? SlidingTtl = null);
}

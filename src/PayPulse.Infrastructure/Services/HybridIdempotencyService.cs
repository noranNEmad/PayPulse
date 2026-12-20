using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PayPulse.Application.Common.Interfaces;
using StackExchange.Redis;

namespace PayPulse.Infrastructure.Services;

/// <summary>
/// Production-ready Idempotency Store powered by Redis (StackExchange.Redis)
/// with automatic graceful fallback to an in-process thread-safe store when Redis is unavailable locally.
/// </summary>
public sealed class HybridIdempotencyService : IIdempotencyService
{
    private readonly IConnectionMultiplexer? _redis;
    private readonly ILogger<HybridIdempotencyService> _logger;

    private static readonly ConcurrentDictionary<string, (IdempotentResponse Response, DateTime ExpiresAt)> MemoryCache = new();
    private static readonly ConcurrentDictionary<string, DateTime> MemoryLocks = new();

    public HybridIdempotencyService(ILogger<HybridIdempotencyService> logger, IConnectionMultiplexer? redis = null)
    {
        _logger = logger;
        _redis = redis;
    }

    private IDatabase? GetRedisDb()
    {
        if (_redis is not null && _redis.IsConnected)
            return _redis.GetDatabase();
        return null;
    }

    public async Task<IdempotentResponse?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        var redisDb = GetRedisDb();
        if (redisDb is not null)
        {
            try
            {
                var raw = await redisDb.StringGetAsync($"idem:resp:{key}");
                if (raw.HasValue)
                    return JsonSerializer.Deserialize<IdempotentResponse>(raw.ToString());
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Redis unavailable for idempotency GET, using in-memory fallback.");
            }
        }

        if (MemoryCache.TryGetValue(key, out var entry))
        {
            if (entry.ExpiresAt > DateTime.UtcNow)
                return entry.Response;
            MemoryCache.TryRemove(key, out _);
        }

        return null;
    }

    public async Task<bool> TryAcquireLockAsync(string key, TimeSpan lockDuration, CancellationToken cancellationToken = default)
    {
        var redisDb = GetRedisDb();
        if (redisDb is not null)
        {
            try
            {
                return await redisDb.StringSetAsync($"idem:lock:{key}", "locked", lockDuration, When.NotExists);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Redis unavailable for idempotency LOCK, using in-memory fallback.");
            }
        }

        var now = DateTime.UtcNow;
        if (MemoryLocks.TryGetValue(key, out var existingExpiry) && existingExpiry <= now)
            MemoryLocks.TryRemove(key, out _);

        return MemoryLocks.TryAdd(key, now.Add(lockDuration));
    }

    public async Task SetAsync(string key, IdempotentResponse response, TimeSpan ttl, CancellationToken cancellationToken = default)
    {
        var redisDb = GetRedisDb();
        if (redisDb is not null)
        {
            try
            {
                var json = JsonSerializer.Serialize(response);
                await redisDb.StringSetAsync($"idem:resp:{key}", json, ttl);
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Redis unavailable for idempotency SET, using in-memory fallback.");
            }
        }

        MemoryCache[key] = (response, DateTime.UtcNow.Add(ttl));
    }

    public async Task ReleaseLockAsync(string key, CancellationToken cancellationToken = default)
    {
        var redisDb = GetRedisDb();
        if (redisDb is not null)
        {
            try
            {
                await redisDb.KeyDeleteAsync($"idem:lock:{key}");
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Redis unavailable for idempotency UNLOCK, using in-memory fallback.");
            }
        }

        MemoryLocks.TryRemove(key, out _);
    }
}

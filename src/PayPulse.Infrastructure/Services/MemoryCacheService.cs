using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;
using PayPulse.Application.Common.Interfaces;

namespace PayPulse.Infrastructure.Services;

/// <summary>
/// Thread-safe application read cache with prefix invalidation so write operations
/// (charges, refunds, webhooks, merchant onboarding) instantly invalidate stale dashboard metrics.
/// </summary>
public sealed class MemoryCacheService(IMemoryCache cache) : ICacheService
{
    private readonly ConcurrentDictionary<string, byte> _trackedKeys = new();

    public async Task<T> GetOrCreateAsync<T>(
        string key,
        Func<CancellationToken, Task<T>> factory,
        TimeSpan ttl,
        CancellationToken cancellationToken = default)
    {
        if (cache.TryGetValue(key, out T? existing) && existing is not null)
            return existing;

        var value = await factory(cancellationToken);

        var options = new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = ttl
        };
        options.RegisterPostEvictionCallback((evictedKey, _, _, _) =>
        {
            if (evictedKey is string k)
                _trackedKeys.TryRemove(k, out _);
        });

        cache.Set(key, value, options);
        _trackedKeys[key] = 0;

        return value;
    }

    public void InvalidateByPrefix(string prefix)
    {
        foreach (var key in _trackedKeys.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                cache.Remove(key);
                _trackedKeys.TryRemove(key, out _);
            }
        }
    }
}

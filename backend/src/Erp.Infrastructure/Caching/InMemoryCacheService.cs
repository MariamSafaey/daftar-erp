using System.Collections.Concurrent;
using Erp.Application.Common.Interfaces;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Erp.Infrastructure.Caching;

/// <summary>
/// Cache-aside over process memory, used when no Redis connection string is configured.
///
/// It keeps the same contract as the Redis implementation, including single-flight on a cold key, so the
/// application behaves identically either way. What it cannot do is share entries between instances:
/// each process has its own copy. That is the right trade for a single-container deployment, and the
/// cache is invalidated by the same explicit Remove calls, so a stale entry lives at most one TTL.
/// </summary>
public class InMemoryCacheService : ICacheService
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> KeyLocks = new();

    private readonly IMemoryCache _cache;
    private readonly ILogger<InMemoryCacheService> _logger;
    private readonly TimeSpan _defaultTtl;

    public InMemoryCacheService(IMemoryCache cache, ILogger<InMemoryCacheService> logger)
    {
        _cache = cache;
        _logger = logger;
        _defaultTtl = TimeSpan.FromMinutes(10);
    }

    public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        if (_cache.TryGetValue(key, out var value) && value is T typed)
            return Task.FromResult<T?>(typed);

        return Task.FromResult<T?>(default);
    }

    public Task SetAsync<T>(string key, T value, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        if (value is null) return Task.CompletedTask;

        _cache.Set(key, value, ttl ?? _defaultTtl);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key, CancellationToken ct = default)
    {
        _cache.Remove(key);
        return Task.CompletedTask;
    }

    /// <summary>Single-flight: a cold key under load produces one database query, not one per request.</summary>
    public async Task<T> GetOrSetAsync<T>(string key, Func<CancellationToken, Task<T>> factory, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        var cached = await GetAsync<T>(key, ct);
        if (cached is not null) return cached;

        var gate = KeyLocks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            cached = await GetAsync<T>(key, ct);
            if (cached is not null) return cached;

            var value = await factory(ct);
            if (value is not null) await SetAsync(key, value, ttl, ct);
            return value;
        }
        finally
        {
            gate.Release();
            if (gate.CurrentCount == 1) KeyLocks.TryRemove(key, out _);
        }
    }
}

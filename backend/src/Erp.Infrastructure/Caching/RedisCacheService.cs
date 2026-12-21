using System.Collections.Concurrent;
using System.Text.Json;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Erp.Infrastructure.Caching;

/// <summary>
/// Cache-aside over Redis. If Redis is unreachable the cache reports a miss and the API keeps
/// serving from the database: a cache outage degrades latency, never availability.
/// </summary>
public class RedisCacheService : ICacheService
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> KeyLocks = new();

    private readonly Lazy<IConnectionMultiplexer?> _connection;
    private readonly ILogger<RedisCacheService> _logger;
    private readonly TimeSpan _defaultTtl;
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public RedisCacheService(IOptions<RedisOptions> options, ILogger<RedisCacheService> logger)
    {
        _logger = logger;
        var settings = options.Value;
        _defaultTtl = TimeSpan.FromMinutes(settings.DefaultTtlMinutes <= 0 ? 10 : settings.DefaultTtlMinutes);

        _connection = new Lazy<IConnectionMultiplexer?>(() =>
        {
            if (!settings.Enabled)
            {
                _logger.LogInformation("Redis caching disabled by configuration");
                return null;
            }

            try
            {
                var config = ConfigurationOptions.Parse(settings.ConnectionString);
                config.AbortOnConnectFail = false;
                config.ConnectTimeout = 2000;
                config.ConnectRetry = 1;
                var connection = ConnectionMultiplexer.Connect(config);
                _logger.LogInformation("Connected to Redis at {Endpoint}", settings.ConnectionString);
                return connection;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Redis unreachable at {Endpoint}; continuing without cache", settings.ConnectionString);
                return null;
            }
        });
    }

    private IDatabase? Database
    {
        get
        {
            var connection = _connection.Value;
            return connection is { IsConnected: true } ? connection.GetDatabase() : null;
        }
    }

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        var db = Database;
        if (db is null) return default;

        try
        {
            var value = await db.StringGetAsync(key);
            return value.HasValue ? JsonSerializer.Deserialize<T>(value!, _json) : default;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cache read failed for {Key}", key);
            return default;
        }
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        var db = Database;
        if (db is null || value is null) return;

        try
        {
            await db.StringSetAsync(key, JsonSerializer.Serialize(value, _json), ttl ?? _defaultTtl);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cache write failed for {Key}", key);
        }
    }

    public async Task RemoveAsync(string key, CancellationToken ct = default)
    {
        var db = Database;
        if (db is null) return;

        try
        {
            await db.KeyDeleteAsync(key);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cache eviction failed for {Key}", key);
        }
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

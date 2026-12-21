using System.Text.Json;
using Erp.Application.Common.Caching;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.IntegrationEvents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Erp.Application.Services;

/// <summary>
/// Applies broker events on the asynchronous side: cache and report invalidation, with an
/// idempotency row per event id so a redelivery cannot apply twice.
/// </summary>
public class IntegrationEventProcessor : IIntegrationEventProcessor
{
    private readonly IProcessedEventStore _processedEvents;
    private readonly ICacheService _cache;
    private readonly ILogger<IntegrationEventProcessor> _logger;

    public IntegrationEventProcessor(
        IProcessedEventStore processedEvents, ICacheService cache, ILogger<IntegrationEventProcessor> logger)
    {
        _processedEvents = processedEvents;
        _cache = cache;
        _logger = logger;
    }

    public async Task<bool> ProcessAsync(string eventName, string payload, CancellationToken ct = default)
    {
        var eventId = ReadEventId(payload);
        if (eventId is null)
        {
            _logger.LogWarning("Discarding {Event} without an event id", eventName);
            return false;
        }

        if (await _processedEvents.ExistsAsync(eventId, ct))
        {
            _logger.LogInformation("Event {EventId} ({Event}) already applied; skipping", eventId, eventName);
            return false;
        }

        switch (eventName)
        {
            case RoutingKeys.StockLow:
                var low = JsonSerializer.Deserialize<StockLowEvent>(payload, JsonOptions);
                if (low is not null) await _cache.RemoveAsync(CacheKeys.StockByWarehouse(low.WarehouseId), ct);
                break;

            case RoutingKeys.OrderCreated:
            case RoutingKeys.OrderStatusChanged:
            case RoutingKeys.PaymentCompleted:
            case RoutingKeys.PaymentRefunded:
                await BumpReportVersionAsync(ct);
                break;

            default:
                _logger.LogDebug("No asynchronous handler for {Event}; recorded as processed", eventName);
                break;
        }

        await _processedEvents.AddAsync(eventId, eventName, ct);
        return true;
    }

    private async Task BumpReportVersionAsync(CancellationToken ct)
    {
        var version = await _cache.GetAsync<int?>(CacheKeys.ReportsVersion, ct) ?? 0;
        await _cache.SetAsync(CacheKeys.ReportsVersion, version + 1, TimeSpan.FromDays(7), ct);
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static string? ReadEventId(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (string.Equals(property.Name, "eventId", StringComparison.OrdinalIgnoreCase))
                    return property.Value.GetString();
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }
}

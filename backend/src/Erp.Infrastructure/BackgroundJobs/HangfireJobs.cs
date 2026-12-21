using Erp.Application.Common.Caching;
using Erp.Application.Common.IntegrationEvents;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Security;
using Erp.Application.Interfaces;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Erp.Infrastructure.BackgroundJobs;

/// <summary>Every 30 minutes: flag stock at or below its reorder level, notify the keepers, publish the event.</summary>
public class LowStockScanJob
{
    private readonly IUnitOfWork _uow;
    private readonly INotificationService _notifications;
    private readonly IMessageBus _bus;
    private readonly ILogger<LowStockScanJob> _logger;

    public LowStockScanJob(IUnitOfWork uow, INotificationService notifications, IMessageBus bus, ILogger<LowStockScanJob> logger)
    {
        _uow = uow;
        _notifications = notifications;
        _bus = bus;
        _logger = logger;
    }

    public async Task Run(CancellationToken ct = default)
    {
        var rows = await _uow.Repository<StockItem>().Query().AsNoTracking()
            .Include(s => s.Product)
            .Include(s => s.Warehouse)
            .Where(s => s.Quantity <= s.Product!.ReorderLevel)
            .OrderBy(s => s.Quantity)
            .Take(100)
            .ToListAsync(ct);

        if (rows.Count == 0)
        {
            _logger.LogInformation("Low stock scan: nothing below the reorder level");
            return;
        }

        var summary = string.Join(", ", rows.Take(5).Select(r => $"{r.Product!.Sku} ({r.Quantity})"));
        await _notifications.SendToRolesAsync(new[] { RoleNames.WarehouseKeeper, RoleNames.Admin },
            $"Low stock: {rows.Count} line(s) at or below the reorder level",
            summary, NotificationType.LowStock, ct: ct);

        foreach (var row in rows)
        {
            await _bus.PublishAsync(new StockLowEvent(Guid.NewGuid(), row.ProductId, row.Product!.Sku,
                row.WarehouseId, row.Quantity, row.Product.ReorderLevel, DateTime.UtcNow),
                RoutingKeys.StockLow, ct);
        }

        _logger.LogInformation("Low stock scan flagged {Count} line(s)", rows.Count);
    }
}

/// <summary>Every 15 minutes: draft orders older than 48 hours expire, so nothing sits half-created forever.</summary>
public class PendingOrderExpiryJob
{
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;
    private readonly ILogger<PendingOrderExpiryJob> _logger;

    public PendingOrderExpiryJob(IUnitOfWork uow, TimeProvider clock, ILogger<PendingOrderExpiryJob> logger)
    {
        _uow = uow;
        _clock = clock;
        _logger = logger;
    }

    public async Task Run(CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var cutoff = now.AddHours(-48);

        var stale = await _uow.Repository<Order>().Query()
            .Where(o => o.Status == OrderStatus.Draft && o.CreatedAt < cutoff)
            .Take(200)
            .ToListAsync(ct);

        foreach (var order in stale)
        {
            order.Cancel("Expired: not confirmed within 48 hours", now);
            _uow.Repository<Order>().Update(order);
        }

        if (stale.Count > 0)
        {
            await _uow.SaveChangesAsync(ct);
            _logger.LogInformation("Expired {Count} draft order(s)", stale.Count);
        }
    }
}

/// <summary>Daily 23:55: per-branch sales totals for the day, cached and reported to branch managers.</summary>
public class DailySalesSummaryJob
{
    private readonly IUnitOfWork _uow;
    private readonly ICacheService _cache;
    private readonly INotificationService _notifications;
    private readonly ILogger<DailySalesSummaryJob> _logger;

    public DailySalesSummaryJob(IUnitOfWork uow, ICacheService cache, INotificationService notifications, ILogger<DailySalesSummaryJob> logger)
    {
        _uow = uow;
        _cache = cache;
        _notifications = notifications;
        _logger = logger;
    }

    public async Task Run(CancellationToken ct = default)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var start = today.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = today.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);

        var branches = await _uow.Repository<Branch>().Query().AsNoTracking().ToListAsync(ct);

        foreach (var branch in branches)
        {
            var orders = await _uow.Repository<Order>().Query().AsNoTracking()
                .Where(o => o.BranchId == branch.Id && o.CreatedAt >= start && o.CreatedAt <= end &&
                            o.Status != OrderStatus.Cancelled)
                .Select(o => o.Total)
                .ToListAsync(ct);

            var revenue = decimal.Round(orders.Sum(), 2);
            var version = await _cache.GetAsync<int?>(CacheKeys.ReportsVersion, ct) ?? 0;

            await _cache.SetAsync(CacheKeys.SalesSummary(today, today, branch.Id, version),
                new { branch = branch.Name, orders = orders.Count, revenue }, TimeSpan.FromMinutes(5), ct);

            await _notifications.SendToBranchAsync(branch.Id, "Daily sales summary",
                $"{branch.Name}: {orders.Count} order(s), {revenue:0.00} today.", NotificationType.Info, ct: ct);
        }

        _logger.LogInformation("Daily sales summary produced for {Count} branch(es)", branches.Count);
    }
}

/// <summary>Daily 02:00: removes refresh tokens and reset tokens that expired or were revoked over 30 days ago.</summary>
public class TokenCleanupJob
{
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;
    private readonly ILogger<TokenCleanupJob> _logger;

    public TokenCleanupJob(IUnitOfWork uow, TimeProvider clock, ILogger<TokenCleanupJob> logger)
    {
        _uow = uow;
        _clock = clock;
        _logger = logger;
    }

    public async Task Run(CancellationToken ct = default)
    {
        var cutoff = _clock.GetUtcNow().UtcDateTime.AddDays(-30);

        var refresh = await _uow.HardDeleteAsync<RefreshToken>(
            t => t.ExpiresAtUtc < cutoff || (t.RevokedAtUtc != null && t.RevokedAtUtc < cutoff), ct);

        var reset = await _uow.HardDeleteAsync<PasswordResetToken>(t => t.ExpiresAtUtc < cutoff, ct);

        _logger.LogInformation("Token cleanup removed {Refresh} refresh token(s) and {Reset} reset token(s)", refresh, reset);
    }
}

/// <summary>Weekly: audit rows older than twelve months are removed, keeping the table bounded.</summary>
public class AuditRetentionJob
{
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;
    private readonly ILogger<AuditRetentionJob> _logger;

    public AuditRetentionJob(IUnitOfWork uow, TimeProvider clock, ILogger<AuditRetentionJob> logger)
    {
        _uow = uow;
        _clock = clock;
        _logger = logger;
    }

    public async Task Run(CancellationToken ct = default)
    {
        var cutoff = _clock.GetUtcNow().UtcDateTime.AddMonths(-12);
        var removed = await _uow.HardDeleteAsync<AuditLog>(l => l.Timestamp < cutoff, ct);

        _logger.LogInformation("Audit retention removed {Count} row(s) older than {Cutoff:yyyy-MM-dd}", removed, cutoff);
    }
}

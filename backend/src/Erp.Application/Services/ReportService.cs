using Erp.Application.Common.Caching;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Options;
using Erp.Application.DTOs.Reports;
using Erp.Application.Interfaces;
using Erp.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Erp.Application.Services;

/// <summary>
/// Sales reporting.
///
/// Two money figures, never one. <b>Invoiced</b> is what the company committed to sell: orders that left
/// draft and were not cancelled, whether or not the customer has paid. <b>Collected</b> is what actually
/// arrived: completed payments only. A report that adds a draft or an unpaid order to "revenue" is
/// telling the owner she earned money she has not earned.
///
/// Day boundaries are the business day in Cairo, not UTC. A sale rung up at 01:00 Cairo time belongs to
/// that Cairo day, even though its UTC timestamp is still the previous day.
/// </summary>
public class ReportService : IReportService
{
    private readonly IUnitOfWork _uow;
    private readonly ICacheService _cache;
    private readonly TimeProvider _clock;
    private readonly TimeZoneInfo _timeZone;

    public ReportService(IUnitOfWork uow, ICacheService cache, IOptions<ReportOptions> options, TimeProvider clock)
    {
        _uow = uow;
        _cache = cache;
        _clock = clock;

        var id = options.Value.TimeZoneId;
        if (string.IsNullOrWhiteSpace(id))
        {
            _timeZone = TimeZoneInfo.Utc;
        }
        else
        {
            try
            {
                _timeZone = TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException ex)
            {
                throw new InvalidOperationException(
                    $"Reports:TimeZoneId '{id}' is not a time zone this machine knows about.", ex);
            }
            catch (InvalidTimeZoneException ex)
            {
                throw new InvalidOperationException(
                    $"Reports:TimeZoneId '{id}' is not a usable time zone on this machine.", ex);
            }
        }
    }

    public DateOnly LocalToday() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(_clock.GetUtcNow().UtcDateTime, _timeZone));

    public async Task<SalesSummaryDto> GetSalesSummaryAsync(DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        if (to < from)
            throw new Domain.Exceptions.ValidationAppException("The end date cannot be before the start date.");

        var version = await _cache.GetAsync<int?>(CacheKeys.ReportsVersion, ct) ?? 0;
        var key = CacheKeys.SalesSummary(from, to, branchId, version);

        return await _cache.GetOrSetAsync(key, token => LoadAsync(from, to, branchId, token),
            TimeSpan.FromMinutes(5), ct);
    }

    private async Task<SalesSummaryDto> LoadAsync(DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct)
    {
        // Half-open range [start, end): the first instant of `from` up to but excluding the first
        // instant of the day after `to`, both converted from Cairo wall-clock time.
        var startUtc = ToUtc(from.ToDateTime(TimeOnly.MinValue));
        var endUtc = ToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue));

        // Invoiced: drafts never counted, cancelled orders never counted.
        var invoiced = await _uow.Repository<Domain.Entities.Order>().Query().AsNoTracking()
            .Where(o => o.CreatedAt >= startUtc && o.CreatedAt < endUtc)
            .Where(o => o.Status != OrderStatus.Draft && o.Status != OrderStatus.Cancelled)
            .Where(o => branchId == null || o.BranchId == branchId)
            .Select(o => new { o.BranchId, BranchName = o.Branch!.Name, o.Total })
            .ToListAsync(ct);

        // Collected: completed payments only, dated by when the money arrived, not when the order was made.
        // A refund moves the payment out of Completed, so refunded money stops counting on its own.
        var collectedRows = await _uow.Repository<Domain.Entities.Payment>().Query().AsNoTracking()
            .Include(p => p.Order!).ThenInclude(o => o.Branch)
            .Where(p => p.Status == PaymentStatus.Completed)
            .Where(p => p.PaidAtUtc != null && p.PaidAtUtc >= startUtc && p.PaidAtUtc < endUtc)
            .Where(p => branchId == null || p.Order!.BranchId == branchId)
            .ToListAsync(ct);

        var collected = collectedRows
            .Select(p => new
            {
                BranchId = p.Order!.BranchId,
                BranchName = p.Order!.Branch?.Name ?? string.Empty,
                p.Amount
            })
            .ToList();

        var byBranch = invoiced
            .Select(o => new { o.BranchId, o.BranchName })
            .Concat(collected.Select(p => new { p.BranchId, p.BranchName }))
            .GroupBy(b => b.BranchId)
            .Select(g => new BranchSalesDto(
                g.Key,
                g.Select(b => b.BranchName).FirstOrDefault(name => !string.IsNullOrEmpty(name)) ?? string.Empty,
                invoiced.Count(o => o.BranchId == g.Key),
                decimal.Round(invoiced.Where(o => o.BranchId == g.Key).Sum(o => o.Total), 2),
                decimal.Round(collected.Where(p => p.BranchId == g.Key).Sum(p => p.Amount), 2)))
            .OrderByDescending(b => b.InvoicedAmount)
            .ThenBy(b => b.BranchName)
            .ToList();

        var orderCount = invoiced.Count;
        var invoicedAmount = decimal.Round(invoiced.Sum(o => o.Total), 2);
        var collectedAmount = decimal.Round(collected.Sum(p => p.Amount), 2);

        return new SalesSummaryDto(from, to, orderCount, invoicedAmount, collectedAmount,
            orderCount == 0 ? 0 : decimal.Round(invoicedAmount / orderCount, 2), byBranch);
    }

    /// <summary>
    /// The UTC instant for a Cairo wall-clock boundary. Cairo moves its clocks forward at midnight on the
    /// last Friday of April, so 00:00 on that date does not exist; the boundary then means the first
    /// instant of the day, which is 01:00 wall clock.
    /// </summary>
    private DateTime ToUtc(DateTime localWallClock)
    {
        var local = DateTime.SpecifyKind(localWallClock, DateTimeKind.Unspecified);
        if (_timeZone.IsInvalidTime(local)) local = local.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(local, _timeZone);
    }

    public async Task<IReadOnlyList<LowStockDto>> GetLowStockAsync(int limit = 100, CancellationToken ct = default)
    {
        var take = Math.Clamp(limit, 1, 500);

        var rows = await _uow.Repository<Domain.Entities.StockItem>().Query().AsNoTracking()
            .Include(s => s.Product)
            .Include(s => s.Warehouse)
            .Where(s => s.Quantity <= s.Product!.ReorderLevel)
            .OrderBy(s => s.Quantity)
            .Take(take)
            .ToListAsync(ct);

        return rows.Select(s => new LowStockDto(
            s.ProductId, s.Product?.Sku ?? string.Empty, s.Product?.Name ?? string.Empty,
            s.WarehouseId, s.Warehouse?.Name ?? string.Empty, s.Quantity, s.Product?.ReorderLevel ?? 0)).ToList();
    }
}

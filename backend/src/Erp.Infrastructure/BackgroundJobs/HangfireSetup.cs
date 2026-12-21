using Hangfire;
using Microsoft.Extensions.Logging;

namespace Erp.Infrastructure.BackgroundJobs;

/// <summary>The five recurring jobs, registered idempotently at startup.</summary>
public static class HangfireSetup
{
    public static void RegisterRecurringJobs(ILogger logger)
    {
        RecurringJob.AddOrUpdate<LowStockScanJob>("low-stock-scan", job => job.Run(CancellationToken.None), "*/30 * * * *");
        RecurringJob.AddOrUpdate<PendingOrderExpiryJob>("pending-order-expiry", job => job.Run(CancellationToken.None), "*/15 * * * *");
        RecurringJob.AddOrUpdate<DailySalesSummaryJob>("daily-sales-summary", job => job.Run(CancellationToken.None), "55 23 * * *");
        RecurringJob.AddOrUpdate<TokenCleanupJob>("refresh-token-cleanup", job => job.Run(CancellationToken.None), "0 2 * * *");
        RecurringJob.AddOrUpdate<AuditRetentionJob>("audit-retention", job => job.Run(CancellationToken.None), "0 3 * * 0");

        logger.LogInformation("Registered 5 recurring Hangfire jobs");
    }
}

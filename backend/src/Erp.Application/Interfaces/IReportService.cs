using Erp.Application.DTOs.Reports;

namespace Erp.Application.Interfaces;

public interface IReportService
{
    Task<SalesSummaryDto> GetSalesSummaryAsync(DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default);
    Task<IReadOnlyList<LowStockDto>> GetLowStockAsync(int limit = 100, CancellationToken ct = default);

    /// <summary>The current date in the reporting time zone (Cairo by default), so a default range matches the business day.</summary>
    DateOnly LocalToday();
}

/// <summary>
/// The report files. One workbook holds every section with the summary first; the same sections are
/// available one at a time for anyone who wants a single table.
/// </summary>
public interface IReportExportService
{
    IReadOnlyList<ReportSectionDto> Sections { get; }

    Task<ReportFileDto> ExportWorkbookAsync(DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default);

    Task<ReportFileDto> ExportSectionAsync(
        string section, string format, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default);
}

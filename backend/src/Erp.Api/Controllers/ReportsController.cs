using Asp.Versioning;
using Erp.Api.Security;
using Erp.Application.Common.Security;
using Erp.Application.DTOs.Reports;
using Erp.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/reports")]
[Authorize]
[Produces("application/json")]
public class ReportsController : ControllerBase
{
    private readonly IReportService _reports;
    private readonly IReportExportService _exports;

    public ReportsController(IReportService reports, IReportExportService exports)
    {
        _reports = reports;
        _exports = exports;
    }

    [HttpGet("sales-summary")]
    [HasPermission(Permissions.Reports.Read)]
    public async Task<ActionResult<SalesSummaryDto>> GetSalesSummary(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid? branchId, CancellationToken ct)
    {
        // Default range follows the business day in Cairo, not the UTC date: between 00:00 and 02:00
        // Cairo time the UTC date is still yesterday, so a UTC default would report the wrong day.
        var end = to ?? _reports.LocalToday();
        var start = from ?? end.AddDays(-29);

        return Ok(await _reports.GetSalesSummaryAsync(start, end, branchId, ct));
    }

    /// <summary>
    /// The sections a file can carry, so the interface can say what the download will contain instead of
    /// describing it from memory.
    /// </summary>
    [HttpGet("export/sections")]
    [HasPermission(Permissions.Reports.Read)]
    public ActionResult<IReadOnlyList<ReportSectionDto>> GetExportSections() => Ok(_exports.Sections);

    /// <summary>
    /// One download with everything: a workbook whose first sheet is the summary, then a sheet per report,
    /// every sheet labelled in Arabic and right-to-left.
    /// </summary>
    [HttpGet("export")]
    [HasPermission(Permissions.Reports.Read)]
    [Produces("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
    public async Task<IActionResult> ExportAll(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid? branchId, CancellationToken ct)
    {
        var (start, end) = Range(from, to);
        var file = await _exports.ExportWorkbookAsync(start, end, branchId, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// One section on its own, as xlsx or csv, for whoever wants a single table. The consolidated workbook
    /// above is the default; this stays for the table-by-table case.
    /// </summary>
    [HttpGet("export/{section}")]
    [HasPermission(Permissions.Reports.Read)]
    public async Task<IActionResult> ExportSection(
        string section, [FromQuery] string? format,
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid? branchId, CancellationToken ct)
    {
        var (start, end) = Range(from, to);
        var file = await _exports.ExportSectionAsync(section, format ?? "xlsx", start, end, branchId, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    [HttpGet("low-stock")]
    [HasPermission(Permissions.Reports.Read)]
    public async Task<ActionResult<IReadOnlyList<LowStockDto>>> GetLowStock([FromQuery] int limit, CancellationToken ct) =>
        Ok(await _reports.GetLowStockAsync(limit == 0 ? 100 : limit, ct));

    /// <summary>The same default range the sales summary uses: the last 30 business days in Cairo.</summary>
    private (DateOnly Start, DateOnly End) Range(DateOnly? from, DateOnly? to)
    {
        var end = to ?? _reports.LocalToday();
        return (from ?? end.AddDays(-29), end);
    }
}

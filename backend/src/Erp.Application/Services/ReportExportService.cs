using System.Globalization;
using System.Text;
using Erp.Application.Common.Export;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Options;
using Erp.Application.DTOs.Reports;
using Erp.Application.Interfaces;
using Erp.Domain.Entities;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Erp.Application.Services;

/// <summary>
/// Builds the report files: one workbook that holds every report section, and one file per section for
/// anyone who wants a single table.
///
/// The workbook is the shape the company asked for - one download, the summary first, then a sheet per
/// report - because a set of loose files forces whoever receives them to open each one and remember which
/// period it came from. Every sheet carries its own title and period, so a sheet that travels alone still
/// says what it is.
/// </summary>
public class ReportExportService : IReportExportService
{
    public const string SalesSummarySection = "sales-summary";
    public const string BranchSalesSection = "branch-sales";
    public const string LowStockSection = "low-stock";

    private static readonly IReadOnlyList<ReportSectionDto> SectionList = new List<ReportSectionDto>
    {
        new(SalesSummarySection, "ملخص المبيعات", "Sales summary"),
        new(BranchSalesSection, "المبيعات حسب الفرع", "Sales by branch"),
        new(LowStockSection, "النواقص", "Low stock")
    };

    private static readonly string[] ArabicMonths =
    {
        "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
        "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
    };

    private readonly IReportService _reports;
    private readonly IUnitOfWork _uow;
    private readonly TimeProvider _clock;
    private readonly TimeZoneInfo _timeZone;

    public ReportExportService(
        IReportService reports, IUnitOfWork uow, TimeProvider clock, IOptions<ReportOptions> options)
    {
        _reports = reports;
        _uow = uow;
        _clock = clock;

        // The same zone the report's day boundaries use, so the file says when it was made in the time the
        // reader lives in rather than in UTC.
        try
        {
            _timeZone = string.IsNullOrWhiteSpace(options.Value.TimeZoneId)
                ? TimeZoneInfo.Utc
                : TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            _timeZone = TimeZoneInfo.Utc;
        }
        catch (InvalidTimeZoneException)
        {
            _timeZone = TimeZoneInfo.Utc;
        }
    }

    public IReadOnlyList<ReportSectionDto> Sections => SectionList;

    public async Task<ReportFileDto> ExportWorkbookAsync(
        DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        var data = await CollectAsync(from, to, branchId, ct);
        var generatedAt = LocalNow();

        var sheets = new List<XlsxSheet>
        {
            SummarySheet(data, generatedAt),
            BranchSalesSheet(data),
            LowStockSheet(data)
        };

        var content = XlsxWriter.Write(sheets);

        return new ReportFileDto(
            $"erp-reports-{to:yyyy-MM-dd}.xlsx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            content);
    }

    public async Task<ReportFileDto> ExportSectionAsync(
        string section, string format, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        var code = (section ?? string.Empty).Trim().ToLowerInvariant();
        var known = SectionList.FirstOrDefault(s => s.Code == code)
                    ?? throw new ValidationAppException(new Dictionary<string, string[]>
                    {
                        ["section"] = new[]
                        {
                            $"Unknown report section '{section}'. Use one of: "
                            + string.Join(", ", SectionList.Select(s => s.Code)) + "."
                        }
                    });

        var data = await CollectAsync(from, to, branchId, ct);
        var generatedAt = LocalNow();

        return format.ToLowerInvariant() switch
        {
            "csv" => CsvFile(known, data),
            "xlsx" => XlsxFile(known, data, generatedAt),
            _ => throw new ValidationAppException(new Dictionary<string, string[]>
            {
                ["format"] = new[] { $"Unknown format '{format}'. Use xlsx or csv." }
            })
        };
    }

    private ReportFileDto XlsxFile(ReportSectionDto section, ReportData data, DateTime generatedAt)
    {
        var sheet = section.Code switch
        {
            SalesSummarySection => SummarySheet(data, generatedAt),
            BranchSalesSection => BranchSalesSheet(data),
            _ => LowStockSheet(data)
        };

        return new ReportFileDto(
            $"erp-{section.Code}-{data.To:yyyy-MM-dd}.xlsx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            XlsxWriter.Write(new[] { sheet }));
    }

    private static ReportFileDto CsvFile(ReportSectionDto section, ReportData data)
    {
        var (headers, rows) = section.Code switch
        {
            SalesSummarySection => SummaryTable(data),
            BranchSalesSection => BranchTable(data),
            _ => LowStockTable(data)
        };

        var builder = new StringBuilder();

        // A byte-order mark, because without it Excel reads a UTF-8 CSV as the local code page and every
        // Arabic header arrives as mojibake.
        builder.Append('\uFEFF');
        builder.Append(string.Join(",", headers.Select(Quote)));
        builder.Append("\r\n");

        foreach (var row in rows)
        {
            builder.Append(string.Join(",", row.Select(Quote)));
            builder.Append("\r\n");
        }

        return new ReportFileDto(
            $"erp-{section.Code}-{data.To:yyyy-MM-dd}.csv",
            "text/csv; charset=utf-8",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(builder.ToString()));
    }

    private static string Quote(string value)
    {
        var needsQuotes = value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r');
        var escaped = value.Replace("\"", "\"\"");
        return needsQuotes ? $"\"{escaped}\"" : escaped;
    }

    private async Task<ReportData> CollectAsync(DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct)
    {
        var summary = await _reports.GetSalesSummaryAsync(from, to, branchId, ct);
        var lowStock = await _reports.GetLowStockAsync(500, ct);

        var branchLabel = "كل الفروع";

        if (branchId is { } id)
        {
            var branch = await _uow.Repository<Branch>().Query().AsNoTracking()
                .Where(b => b.Id == id)
                .Select(b => b.Name)
                .FirstOrDefaultAsync(ct);

            if (branch is null) throw new NotFoundException("Branch", id);
            branchLabel = branch;
        }

        return new ReportData(summary, lowStock, branchLabel, from, to);
    }

    // ---- the summary sheet ---------------------------------------------------------------------

    private static XlsxSheet SummarySheet(ReportData data, DateTime generatedAt)
    {
        var sheet = new XlsxSheet("الملخص", 34, 22)
            .Title("تقرير المبيعات والمخزون");

        sheet.Label("من", XlsxCell.T(ArabicDate(data.From)));
        sheet.Label("إلى", XlsxCell.T(ArabicDate(data.To)));
        sheet.Label("الفرع", XlsxCell.T(data.BranchLabel));
        sheet.Label("وقت الإنشاء", XlsxCell.D(generatedAt));
        sheet.Blank();

        sheet.Section("ملخص المبيعات");
        sheet.Header("البند", "القيمة");
        sheet.Add(XlsxRowStyle.Normal, XlsxCell.T("عدد الطلبات"), XlsxCell.N(data.Summary.OrderCount));
        sheet.Add(XlsxRowStyle.Normal, XlsxCell.T("المحجوز (ج.م)"), XlsxCell.M(data.Summary.InvoicedAmount));
        sheet.Add(XlsxRowStyle.Normal, XlsxCell.T("المبلغ المحصل (ج.م)"), XlsxCell.M(data.Summary.CollectedAmount));
        sheet.Add(XlsxRowStyle.Normal, XlsxCell.T("متوسط قيمة الطلب (ج.م)"),
            XlsxCell.M(data.Summary.AverageInvoicedOrderValue));
        sheet.Blank();

        sheet.Section("أقسام هذا الملف");
        sheet.Header("القسم", "عدد الصفوف");
        sheet.Add(XlsxRowStyle.Normal, XlsxCell.T(SectionList[1].TitleAr),
            XlsxCell.N(data.Summary.ByBranch.Count));
        sheet.Add(XlsxRowStyle.Normal, XlsxCell.T(SectionList[2].TitleAr),
            XlsxCell.N(data.LowStock.Count));

        return sheet;
    }

    private static (string[] Headers, List<string[]> Rows) SummaryTable(ReportData data) =>
    (
        new[] { "البند", "القيمة" },
        new List<string[]>
        {
            new[] { "من", data.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
            new[] { "إلى", data.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
            new[] { "الفرع", data.BranchLabel },
            new[] { "عدد الطلبات", data.Summary.OrderCount.ToString(CultureInfo.InvariantCulture) },
            new[] { "المحجوز (ج.م)", Money(data.Summary.InvoicedAmount) },
            new[] { "المبلغ المحصل (ج.م)", Money(data.Summary.CollectedAmount) },
            new[] { "متوسط قيمة الطلب (ج.م)", Money(data.Summary.AverageInvoicedOrderValue) }
        }
    );

    // ---- one sheet per report ------------------------------------------------------------------

    private static XlsxSheet BranchSalesSheet(ReportData data)
    {
        var sheet = new XlsxSheet("المبيعات حسب الفرع", 30, 14, 18, 18)
            .Title($"المبيعات حسب الفرع — من {ArabicDate(data.From)} إلى {ArabicDate(data.To)}")
            .Blank()
            .Header("الفرع", "عدد الطلبات", "المحجوز (ج.م)", "المبلغ المحصل (ج.م)");

        foreach (var branch in data.Summary.ByBranch)
        {
            sheet.Add(XlsxRowStyle.Normal,
                XlsxCell.T(branch.BranchName),
                XlsxCell.N(branch.OrderCount),
                XlsxCell.M(branch.InvoicedAmount),
                XlsxCell.M(branch.CollectedAmount));
        }

        sheet.Add(XlsxRowStyle.Total,
            XlsxCell.T("الإجمالي", bold: true),
            XlsxCell.N(data.Summary.OrderCount),
            XlsxCell.M(data.Summary.InvoicedAmount),
            XlsxCell.M(data.Summary.CollectedAmount));

        return sheet;
    }

    private static (string[] Headers, List<string[]> Rows) BranchTable(ReportData data)
    {
        var rows = data.Summary.ByBranch
            .Select(branch => new[]
            {
                branch.BranchName,
                branch.OrderCount.ToString(CultureInfo.InvariantCulture),
                Money(branch.InvoicedAmount),
                Money(branch.CollectedAmount)
            })
            .ToList();

        rows.Add(new[]
        {
            "الإجمالي",
            data.Summary.OrderCount.ToString(CultureInfo.InvariantCulture),
            Money(data.Summary.InvoicedAmount),
            Money(data.Summary.CollectedAmount)
        });

        return (new[] { "الفرع", "عدد الطلبات", "المحجوز (ج.م)", "المبلغ المحصل (ج.م)" }, rows);
    }

    private static XlsxSheet LowStockSheet(ReportData data)
    {
        var sheet = new XlsxSheet("النواقص", 16, 40, 28, 10, 14)
            .Title("الأصناف عند حد إعادة الطلب أو تحته")
            .Blank()
            .Header("الصنف", "الاسم", "المخزن", "الكمية", "حد إعادة الطلب");

        foreach (var item in data.LowStock)
        {
            sheet.Add(XlsxRowStyle.Normal,
                XlsxCell.T(item.Sku),
                XlsxCell.T(item.ProductName),
                XlsxCell.T(item.WarehouseName),
                XlsxCell.N(item.Quantity),
                XlsxCell.N(item.ReorderLevel));
        }

        if (data.LowStock.Count == 0)
            sheet.Note("لا توجد أصناف تحت حد إعادة الطلب في هذه الفترة.");

        return sheet;
    }

    private static (string[] Headers, List<string[]> Rows) LowStockTable(ReportData data) =>
    (
        new[] { "الصنف", "الاسم", "المخزن", "الكمية", "حد إعادة الطلب" },
        data.LowStock
            .Select(item => new[]
            {
                item.Sku,
                item.ProductName,
                item.WarehouseName,
                item.Quantity.ToString(CultureInfo.InvariantCulture),
                item.ReorderLevel.ToString(CultureInfo.InvariantCulture)
            })
            .ToList()
    );

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>
    /// A date written the way it is read: "1 ديسمبر 2026". An ISO date in a right-to-left line is ambiguous -
    /// the hyphens let the segments reorder on screen - and a report is read by a person, not parsed.
    /// </summary>
    private static string ArabicDate(DateOnly date) =>
        // A right-to-left mark first: without it the leading day number is reordered to the far end of the
        // line and "1 ديسمبر 2026" reads as "ديسمبر 2026 1".
        "\u200F" + $"{date.Day} {ArabicMonths[date.Month - 1]} {date.Year}";

    private DateTime LocalNow() => TimeZoneInfo.ConvertTimeFromUtc(_clock.GetUtcNow().UtcDateTime, _timeZone);

    private sealed record ReportData(
        SalesSummaryDto Summary,
        IReadOnlyList<LowStockDto> LowStock,
        string BranchLabel,
        DateOnly From,
        DateOnly To);
}

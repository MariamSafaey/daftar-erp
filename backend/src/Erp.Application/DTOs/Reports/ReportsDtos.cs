namespace Erp.Application.DTOs.Reports;

/// <summary>
/// One branch's contribution to the period. The two money figures are deliberately separate:
/// <paramref name="InvoicedAmount"/> is what the branch committed to sell (orders that left draft,
/// cancelled orders excluded), and <paramref name="CollectedAmount"/> is what the branch actually took
/// in (completed payments only). They differ whenever an order is confirmed but not yet paid.
/// </summary>
public record BranchSalesDto(
    Guid BranchId,
    string BranchName,
    int OrderCount,
    decimal InvoicedAmount,
    decimal CollectedAmount);

/// <summary>
/// The sales summary for a date range, with Cairo-local day boundaries.
/// </summary>
/// <param name="InvoicedAmount">المحجوز: totals of orders that left draft and were not cancelled.</param>
/// <param name="CollectedAmount">المحصّل: sums of completed payments received in the period.</param>
/// <param name="AverageInvoicedOrderValue">Invoiced amount divided by the number of invoiced orders.</param>
public record SalesSummaryDto(
    DateOnly From,
    DateOnly To,
    int OrderCount,
    decimal InvoicedAmount,
    decimal CollectedAmount,
    decimal AverageInvoicedOrderValue,
    IReadOnlyList<BranchSalesDto> ByBranch);

/// <summary>One report section a file can hold. The title is the sheet name, in Arabic.</summary>
public record ReportSectionDto(string Code, string TitleAr, string TitleEn);

/// <summary>A finished file, ready to stream: name, content type and bytes.</summary>
public record ReportFileDto(string FileName, string ContentType, byte[] Content);

public record LowStockDto(
    Guid ProductId, string Sku, string ProductName, Guid WarehouseId, string WarehouseName,
    int Quantity, int ReorderLevel);

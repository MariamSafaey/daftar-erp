using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Erp.Application.Common.Options;
using Erp.Application.DTOs.Reports;
using Erp.Application.Services;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace Erp.UnitTests.Services;

/// <summary>
/// The one-download report file. The export used to be a table at a time, so "everything" meant opening a
/// handful of files and remembering which period each came from. These tests read the produced workbook
/// apart: the sheet order, the Arabic labels, the numbers as numbers, and the per-section files that stay
/// available for anyone who wants a single table.
/// </summary>
public class ReportExportTests
{
    private static readonly DateOnly Day = new(2026, 12, 19);

    private static ReportExportService Build(TestDb db) =>
        new(new ReportService(db.Uow, new FakeCache(), Options.Create(new ReportOptions()), db.Clock), db.Uow,
            db.Clock, Options.Create(new ReportOptions()));

    private static async Task SeedAsync(TestDb db)
    {
        var cairo = new Branch { Code = "CAI", Name = "Cairo Branch" };
        var alex = new Branch { Code = "ALX", Name = "Alexandria Branch" };
        db.Context.Branches.AddRange(cairo, alex);

        var product = new Product
        {
            Sku = "STA-1001", Name = "A4 Copy Paper", Category = new Category { Name = "Paper" },
            UnitPrice = 95m, CostPrice = 62m, ReorderLevel = 40
        };
        db.Context.Products.Add(product);
        db.Context.StockItems.Add(new StockItem { Product = product, Warehouse = new Warehouse { Code = "CAI-W1", Name = "Cairo Main", Branch = cairo }, Quantity = 4 });

        var customer = new Customer { Name = "Nile Trading Co." };
        db.Context.Customers.Add(customer);

        db.Context.Orders.Add(new Order
        {
            OrderNumber = "ORD-1", Customer = customer, Branch = cairo,
            Warehouse = new Warehouse { Code = "CAI-W2", Name = "Cairo Overflow", Branch = cairo },
            Status = OrderStatus.Confirmed, SubTotal = 1000m, Total = 1000m,
            CreatedAt = new DateTime(2026, 12, 19, 9, 0, 0, DateTimeKind.Utc)
        });

        await db.Context.SaveChangesAsync();
    }

    private static List<string> SheetNames(byte[] workbook)
    {
        using var zip = new ZipArchive(new MemoryStream(workbook), ZipArchiveMode.Read);
        var entry = zip.GetEntry("xl/workbook.xml")!;
        using var stream = entry.Open();
        var document = XDocument.Load(stream);
        XNamespace main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        return document.Descendants(main + "sheet").Select(sheet => sheet.Attribute("name")!.Value).ToList();
    }

    private static string SheetXml(byte[] workbook, int oneBasedIndex)
    {
        using var zip = new ZipArchive(new MemoryStream(workbook), ZipArchiveMode.Read);
        var entry = zip.GetEntry($"xl/worksheets/sheet{oneBasedIndex}.xml")!;
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    [Fact]
    public async Task TheWorkbook_HoldsEverySectionWithTheSummaryFirst()
    {
        using var db = new TestDb();
        await SeedAsync(db);

        var file = await Build(db).ExportWorkbookAsync(Day, Day, null);

        Assert.EndsWith(".xlsx", file.FileName);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file.ContentType);

        var sheets = SheetNames(file.Content);
        Assert.Equal(new[] { "الملخص", "المبيعات حسب الفرع", "النواقص" }, sheets);
    }

    [Fact]
    public async Task EverySheetIsRightToLeftAndLabelledInArabic()
    {
        using var db = new TestDb();
        await SeedAsync(db);

        var workbook = (await Build(db).ExportWorkbookAsync(Day, Day, null)).Content;

        for (var index = 1; index <= 3; index++)
            Assert.Contains("rightToLeft=\"1\"", SheetXml(workbook, index));

        // The summary sheet says what it is, for which period, and which branch.
        var summary = SheetXml(workbook, 1);
        Assert.Contains("تقرير المبيعات والمخزون", summary);
        Assert.Contains("من", summary);
        Assert.Contains("المحجوز (ج.م)", summary);
        Assert.Contains("كل الفروع", summary);

        var branches = SheetXml(workbook, 2);
        Assert.Contains("الفرع", branches);
        Assert.Contains("Cairo Branch", branches);

        var lowStock = SheetXml(workbook, 3);
        Assert.Contains("الصنف", lowStock);
        Assert.Contains("STA-1001", lowStock);
    }

    [Fact]
    public async Task MoneyIsWrittenAsANumber_SoAColumnCanBeSummed()
    {
        using var db = new TestDb();
        await SeedAsync(db);

        var workbook = (await Build(db).ExportWorkbookAsync(Day, Day, null)).Content;
        var branches = SheetXml(workbook, 2);

        // 1,000 invoiced, as a numeric cell rather than the text "1,000.00".
        Assert.Contains("<v>1000</v>", branches);
        Assert.DoesNotContain(">1,000.00<", branches);
    }

    [Fact]
    public async Task ASingleSection_IsStillAvailableOnItsOwn()
    {
        using var db = new TestDb();
        await SeedAsync(db);

        var xlsx = await Build(db).ExportSectionAsync(ReportExportService.LowStockSection, "xlsx", Day, Day, null);
        Assert.EndsWith(".xlsx", xlsx.FileName);
        Assert.Equal(new[] { "النواقص" }, SheetNames(xlsx.Content));

        var csv = await Build(db).ExportSectionAsync(ReportExportService.BranchSalesSection, "csv", Day, Day, null);
        Assert.EndsWith(".csv", csv.FileName);
        Assert.Equal("text/csv; charset=utf-8", csv.ContentType);

        // A byte-order mark, or Excel reads the Arabic headers as mojibake.
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, csv.Content.Take(3).ToArray());

        var text = Encoding.UTF8.GetString(csv.Content);
        Assert.StartsWith("\uFEFFالفرع,عدد الطلبات,المحجوز (ج.م),المبلغ المحصل (ج.م)", text);
        Assert.Contains("Cairo Branch", text);
        Assert.Contains("الإجمالي", text);
    }

    [Fact]
    public async Task AnUnknownSectionOrFormat_IsRefusedWithTheOptions()
    {
        using var db = new TestDb();
        await SeedAsync(db);

        var section = await Assert.ThrowsAsync<ValidationAppException>(
            () => Build(db).ExportSectionAsync("profit-and-loss", "xlsx", Day, Day, null));
        Assert.Contains("low-stock", section.Errors["section"][0]);

        var format = await Assert.ThrowsAsync<ValidationAppException>(
            () => Build(db).ExportSectionAsync(ReportExportService.LowStockSection, "pdf", Day, Day, null));
        Assert.Contains("xlsx or csv", format.Errors["format"][0]);
    }

    [Fact]
    public async Task AWorkbookForABranch_SaysWhichBranchItCovers()
    {
        using var db = new TestDb();
        await SeedAsync(db);
        var cairo = await db.Context.Branches.FirstAsync(b => b.Code == "CAI");

        var file = await Build(db).ExportWorkbookAsync(Day, Day, cairo.Id, default);

        Assert.Contains("Cairo Branch", SheetXml(file.Content, 1));
    }
}

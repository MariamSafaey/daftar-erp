using Erp.Application.Common.Caching;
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
/// Finding 01. The report used to call every non-cancelled order "revenue", so a draft nobody confirmed and
/// an order nobody paid for both inflated the number the owner reads every morning. These tests pin the two
/// figures apart and pin the day boundaries to Cairo wall-clock time.
/// </summary>
public class ReportServiceTests
{
    private static readonly DateOnly Day = new(2026, 12, 19);

    // Cairo is UTC+2 in December, so the Cairo day 2026-12-19 runs from 2026-12-18T22:00Z to 2026-12-19T22:00Z.
    private static DateTime CairoMorning(int day = 19) => new(2026, 12, day, 9, 0, 0, DateTimeKind.Utc);

    private static ReportService Build(TestDb db, FakeCache? cache = null) =>
        new(db.Uow, cache ?? new FakeCache(), Options.Create(new ReportOptions()), db.Clock);

    private static async Task<Branch> SeedBranchAsync(TestDb db, string code, string name)
    {
        var branch = new Branch { Code = code, Name = name };
        db.Context.Branches.Add(branch);
        await db.Context.SaveChangesAsync();
        return branch;
    }

    private static async Task<Order> AddOrderAsync(
        TestDb db, Branch branch, decimal total, OrderStatus status = OrderStatus.Confirmed,
        DateTime? createdAt = null)
    {
        var order = new Order
        {
            OrderNumber = $"ORD-{Guid.NewGuid():N}"[..16],
            CustomerId = Guid.NewGuid(),
            BranchId = branch.Id,
            Branch = branch,
            WarehouseId = Guid.NewGuid(),
            Status = status,
            Total = total,
            CreatedAt = createdAt ?? CairoMorning()
        };
        db.Context.Orders.Add(order);
        await db.Context.SaveChangesAsync();
        return order;
    }

    private static async Task<Payment> AddPaymentAsync(
        TestDb db, Order order, decimal amount, PaymentStatus status = PaymentStatus.Completed,
        DateTime? paidAt = null)
    {
        var payment = new Payment
        {
            OrderId = order.Id,
            Amount = amount,
            Method = PaymentMethod.Cash,
            Status = status,
            PaidAtUtc = status == PaymentStatus.Completed ? paidAt ?? CairoMorning() : null
        };
        db.Context.Payments.Add(payment);
        await db.Context.SaveChangesAsync();
        return payment;
    }

    // ---- the two figures -----------------------------------------------------------------------

    [Fact]
    public async Task SalesSummary_SumsInvoicedAmountAndExcludesCancelledOrders()
    {
        using var db = new TestDb();
        var branch = await SeedBranchAsync(db, "CAI", "Cairo Branch");
        await AddOrderAsync(db, branch, 450m);
        await AddOrderAsync(db, branch, 550m);
        await AddOrderAsync(db, branch, 999m, OrderStatus.Cancelled);

        var summary = await Build(db).GetSalesSummaryAsync(Day, Day, null);

        Assert.Equal(2, summary.OrderCount);
        Assert.Equal(1000m, summary.InvoicedAmount);
        Assert.Equal(500m, summary.AverageInvoicedOrderValue);
        Assert.Equal(0m, summary.CollectedAmount);
    }

    [Fact]
    public async Task SalesSummary_DraftOrdersAreNotInvoiced()
    {
        using var db = new TestDb();
        var branch = await SeedBranchAsync(db, "CAI", "Cairo Branch");
        await AddOrderAsync(db, branch, 450m);
        await AddOrderAsync(db, branch, 5000m, OrderStatus.Draft);

        var summary = await Build(db).GetSalesSummaryAsync(Day, Day, null);

        Assert.Equal(1, summary.OrderCount);
        Assert.Equal(450m, summary.InvoicedAmount);
    }

    [Fact]
    public async Task SalesSummary_AConfirmedOrderNobodyPaidForIsInvoicedButNotCollected()
    {
        using var db = new TestDb();
        var branch = await SeedBranchAsync(db, "CAI", "Cairo Branch");
        await AddOrderAsync(db, branch, 1000m, OrderStatus.Confirmed);

        var summary = await Build(db).GetSalesSummaryAsync(Day, Day, null);

        Assert.Equal(1000m, summary.InvoicedAmount);
        Assert.Equal(0m, summary.CollectedAmount);
    }

    [Fact]
    public async Task SalesSummary_PartialPaymentCountsOnlyTheMoneyReceived()
    {
        using var db = new TestDb();
        var branch = await SeedBranchAsync(db, "CAI", "Cairo Branch");
        var order = await AddOrderAsync(db, branch, 1000m, OrderStatus.Confirmed);
        await AddPaymentAsync(db, order, 400m);

        var summary = await Build(db).GetSalesSummaryAsync(Day, Day, null);

        Assert.Equal(1000m, summary.InvoicedAmount);
        Assert.Equal(400m, summary.CollectedAmount);
    }

    [Fact]
    public async Task SalesSummary_IgnoresPendingFailedAndRefundedPayments()
    {
        using var db = new TestDb();
        var branch = await SeedBranchAsync(db, "CAI", "Cairo Branch");
        var order = await AddOrderAsync(db, branch, 1000m, OrderStatus.Paid);
        await AddPaymentAsync(db, order, 600m);
        await AddPaymentAsync(db, order, 100m, PaymentStatus.Pending);
        await AddPaymentAsync(db, order, 200m, PaymentStatus.Failed);
        await AddPaymentAsync(db, order, 300m, PaymentStatus.Refunded);

        var summary = await Build(db).GetSalesSummaryAsync(Day, Day, null);

        Assert.Equal(600m, summary.CollectedAmount);
    }

    [Fact]
    public async Task SalesSummary_DatesCollectedMoneyByWhenItArrivedNotWhenTheOrderWasPlaced()
    {
        using var db = new TestDb();
        var branch = await SeedBranchAsync(db, "CAI", "Cairo Branch");
        var yesterday = await AddOrderAsync(db, branch, 800m, OrderStatus.Confirmed,
            createdAt: new DateTime(2026, 12, 18, 9, 0, 0, DateTimeKind.Utc));
        await AddPaymentAsync(db, yesterday, 800m, paidAt: CairoMorning());

        var summary = await Build(db).GetSalesSummaryAsync(Day, Day, null);

        Assert.Equal(0, summary.OrderCount);          // invoiced yesterday
        Assert.Equal(0m, summary.InvoicedAmount);
        Assert.Equal(800m, summary.CollectedAmount);  // collected today
    }

    // ---- Cairo day boundaries ------------------------------------------------------------------

    [Fact]
    public async Task SalesSummary_UsesCairoDayBoundaries_NotUtc()
    {
        using var db = new TestDb();
        var branch = await SeedBranchAsync(db, "CAI", "Cairo Branch");

        // 22:30Z on 19 December is 00:30 on 20 December in Cairo: the sale belongs to the 20th.
        await AddOrderAsync(db, branch, 300m, createdAt: new DateTime(2026, 12, 19, 22, 30, 0, DateTimeKind.Utc));
        // 21:30Z on 19 December is 23:30 on 19 December in Cairo: it belongs to the 19th.
        await AddOrderAsync(db, branch, 200m, createdAt: new DateTime(2026, 12, 19, 21, 30, 0, DateTimeKind.Utc));

        var nineteenth = await Build(db).GetSalesSummaryAsync(Day, Day, null);
        var twentieth = await Build(db).GetSalesSummaryAsync(Day.AddDays(1), Day.AddDays(1), null);

        Assert.Equal(1, nineteenth.OrderCount);
        Assert.Equal(200m, nineteenth.InvoicedAmount);
        Assert.Equal(1, twentieth.OrderCount);
        Assert.Equal(300m, twentieth.InvoicedAmount);
    }

    [Fact]
    public async Task SalesSummary_LocalTodayFollowsCairoNotUtc()
    {
        using var db = new TestDb();
        // 2026-12-19T22:30Z is already 2026-12-20 in Cairo.
        db.Clock.Now = new DateTimeOffset(2026, 12, 19, 22, 30, 0, TimeSpan.Zero);

        Assert.Equal(new DateOnly(2026, 12, 20), Build(db).LocalToday());
    }

    // ---- shape, caching and grouping -----------------------------------------------------------

    [Fact]
    public async Task SalesSummary_GroupsByBranchAndOrdersByInvoicedAmount()
    {
        using var db = new TestDb();
        var cairo = await SeedBranchAsync(db, "CAI", "Cairo Branch");
        var alex = await SeedBranchAsync(db, "ALX", "Alexandria Branch");
        await AddOrderAsync(db, cairo, 100m);
        await AddOrderAsync(db, cairo, 200m);
        await AddOrderAsync(db, alex, 500m);

        var summary = await Build(db).GetSalesSummaryAsync(Day, Day, null);

        Assert.Equal(2, summary.ByBranch.Count);
        Assert.Equal("Alexandria Branch", summary.ByBranch[0].BranchName);
        Assert.Equal(500m, summary.ByBranch[0].InvoicedAmount);
        Assert.Equal("Cairo Branch", summary.ByBranch[1].BranchName);
        Assert.Equal(300m, summary.ByBranch[1].InvoicedAmount);
        Assert.Equal(2, summary.ByBranch[1].OrderCount);
    }

    [Fact]
    public async Task SalesSummary_BranchRowsCarryInvoicedAndCollectedSeparately()
    {
        using var db = new TestDb();
        var branch = await SeedBranchAsync(db, "CAI", "Cairo Branch");
        var order = await AddOrderAsync(db, branch, 900m, OrderStatus.Confirmed);
        await AddPaymentAsync(db, order, 250m);

        var summary = await Build(db).GetSalesSummaryAsync(Day, Day, null);

        var row = Assert.Single(summary.ByBranch);
        Assert.Equal(900m, row.InvoicedAmount);
        Assert.Equal(250m, row.CollectedAmount);
    }

    [Fact]
    public async Task SalesSummary_FiltersToASingleBranch()
    {
        using var db = new TestDb();
        var cairo = await SeedBranchAsync(db, "CAI", "Cairo Branch");
        var alex = await SeedBranchAsync(db, "ALX", "Alexandria Branch");
        await AddOrderAsync(db, cairo, 100m);
        await AddOrderAsync(db, alex, 500m);

        var summary = await Build(db).GetSalesSummaryAsync(Day, Day, cairo.Id);

        Assert.Equal(1, summary.OrderCount);
        Assert.Equal(100m, summary.InvoicedAmount);
        Assert.Single(summary.ByBranch);
    }

    [Fact]
    public async Task SalesSummary_ExcludesOrdersOutsideTheRange()
    {
        using var db = new TestDb();
        var branch = await SeedBranchAsync(db, "CAI", "Cairo Branch");
        await AddOrderAsync(db, branch, 100m, createdAt: new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc));
        await AddOrderAsync(db, branch, 200m, createdAt: new DateTime(2026, 12, 19, 20, 0, 0, DateTimeKind.Utc));

        var summary = await Build(db).GetSalesSummaryAsync(Day, Day, null);

        Assert.Equal(1, summary.OrderCount);
        Assert.Equal(200m, summary.InvoicedAmount);
    }

    [Fact]
    public async Task SalesSummary_WithNoOrders_ReturnsZeroesInsteadOfDividingByZero()
    {
        using var db = new TestDb();
        await SeedBranchAsync(db, "CAI", "Cairo Branch");

        var summary = await Build(db).GetSalesSummaryAsync(Day, Day, null);

        Assert.Equal(0, summary.OrderCount);
        Assert.Equal(0m, summary.InvoicedAmount);
        Assert.Equal(0m, summary.CollectedAmount);
        Assert.Equal(0m, summary.AverageInvoicedOrderValue);
        Assert.Empty(summary.ByBranch);
    }

    [Fact]
    public async Task SalesSummary_WithAnInvertedRange_IsRejected()
    {
        using var db = new TestDb();
        var ex = await Assert.ThrowsAsync<ValidationAppException>(() =>
            Build(db).GetSalesSummaryAsync(new DateOnly(2026, 12, 20), Day, null));

        Assert.Contains("end date", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SalesSummary_IsServedFromTheCacheOnTheSecondCall()
    {
        using var db = new TestDb();
        var branch = await SeedBranchAsync(db, "CAI", "Cairo Branch");
        await AddOrderAsync(db, branch, 100m);
        var cache = new FakeCache();
        var service = Build(db, cache);

        var first = await service.GetSalesSummaryAsync(Day, Day, null);
        await AddOrderAsync(db, branch, 400m);
        var second = await service.GetSalesSummaryAsync(Day, Day, null);

        Assert.Equal(100m, first.InvoicedAmount);
        Assert.Equal(100m, second.InvoicedAmount);
        Assert.True(cache.Hits > 0);
    }

    [Fact]
    public async Task LowStock_ReturnsRowsAtOrBelowTheReorderLevelLowestFirst()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 4, reorderLevel: 10);
        var second = new Product
        {
            Sku = "SKU-LOW-2", Name = "Second product", CategoryId = product.CategoryId,
            UnitPrice = 10m, CostPrice = 5m, ReorderLevel = 10
        };
        var healthy = new Product
        {
            Sku = "SKU-OK-3", Name = "Well stocked", CategoryId = product.CategoryId,
            UnitPrice = 10m, CostPrice = 5m, ReorderLevel = 10
        };
        db.Context.Products.AddRange(second, healthy);
        db.Context.StockItems.Add(new StockItem { ProductId = second.Id, WarehouseId = warehouse.Id, Quantity = 1 });
        db.Context.StockItems.Add(new StockItem { ProductId = healthy.Id, WarehouseId = warehouse.Id, Quantity = 50 });
        await db.Context.SaveChangesAsync();

        var rows = await Build(db).GetLowStockAsync();

        Assert.Equal(2, rows.Count);
        Assert.Equal(1, rows[0].Quantity);
        Assert.Equal(4, rows[1].Quantity);
        Assert.Equal("SKU-LOW-2", rows[0].Sku);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(0, 1)]
    [InlineData(1000, 3)]
    public async Task LowStock_ClampsTheLimit(int requested, int expectedRows)
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 1, reorderLevel: 10);
        for (var i = 0; i < 2; i++)
        {
            var extra = new Product
            {
                Sku = $"SKU-X{i}", Name = $"Extra {i}", CategoryId = product.CategoryId,
                UnitPrice = 5m, CostPrice = 2m, ReorderLevel = 10
            };
            db.Context.Products.Add(extra);
            db.Context.StockItems.Add(new StockItem { ProductId = extra.Id, WarehouseId = warehouse.Id, Quantity = 2 });
        }

        await db.Context.SaveChangesAsync();

        var rows = await Build(db).GetLowStockAsync(requested);
        Assert.Equal(expectedRows, rows.Count);
    }
}

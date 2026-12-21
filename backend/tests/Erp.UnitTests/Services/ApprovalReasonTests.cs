using Erp.Application.DTOs.Governance;
using Erp.Application.DTOs.Sales;
using Erp.Application.DTOs.Catalog;
using Erp.Application.Services;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Erp.UnitTests.Services;

/// <summary>
/// A generated request says why it exists as a code plus its facts, never as an English sentence in the
/// comments field: that field belongs to people, and the interface renders the code in the reader's language.
/// </summary>
public class ApprovalReasonTests
{
    private sealed record Fixture(Customer Customer, Branch Branch, Warehouse Warehouse, Product Product);

    private static StockService Stock(TestDb db, FakeApprovals approvals) =>
        new(db.Uow, new FakeCache(), approvals, db.CurrentUser, Options.Create(TestOptions.Approvals),
            NullLogger<StockService>.Instance);

    private static OrderService Orders(TestDb db, FakeApprovals approvals) =>
        new(db.Uow, new FakeBus(), new FakeCache(), approvals, db.CurrentUser, db.OrderNumbers,
            new OrderAccessPolicy(db.Uow, db.CurrentUser), new FakeOrderRealtime(),
            Options.Create(TestOptions.Approvals), db.Clock, NullLogger<OrderService>.Instance);

    private static ApprovalService Approvals(TestDb db) =>
        new(db.Uow, new FakeNotifications(), new FakeBus(), db.CurrentUser, new FakeCache(), db.Clock,
            NullLogger<ApprovalService>.Instance);

    private static async Task<Fixture> SeedAsync(TestDb db)
    {
        var branch = await db.SeedBranchAsync("CAI");
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 100);
        var customer = new Customer { Name = "Nile Trading Co." };
        db.Context.Customers.Add(customer);
        await db.Context.SaveChangesAsync();
        return new Fixture(customer, branch, warehouse, product);
    }

    [Fact]
    public async Task ALargeStockCorrection_CarriesAReasonCodeAndItsFactsInsteadOfASentence()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var approvals = new FakeApprovals();
        db.CurrentUser.UserId = Guid.NewGuid();

        var result = await Stock(db, approvals).AdjustAsync(new AdjustStockRequest(
            f.Product.Id, f.Warehouse.Id, -70, StockMovementType.Adjustment, "COR-9", "damaged in transit"));

        Assert.False(result.Applied);
        var details = Assert.Single(approvals.Details);

        Assert.Equal("stock.adjust.large_correction", details!.ReasonCode);
        Assert.Equal("-70", details.Facts!["quantity"]);
        Assert.Equal(f.Product.Sku, details.Facts["productSku"]);
        Assert.Equal(f.Warehouse.Code, details.Facts["warehouseCode"]);
        Assert.Equal("Adjustment", details.Facts["movementType"]);

        // Comments hold the person's note, not a generated sentence.
        Assert.Equal("damaged in transit", Assert.Single(approvals.Comments));
    }

    [Fact]
    public async Task ALargeStockCorrectionWithoutANote_LeavesTheCommentsEmpty()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var approvals = new FakeApprovals();
        db.CurrentUser.UserId = Guid.NewGuid();

        await Stock(db, approvals).AdjustAsync(new AdjustStockRequest(
            f.Product.Id, f.Warehouse.Id, 70, StockMovementType.Adjustment, null, null));

        Assert.Null(Assert.Single(approvals.Comments));
        Assert.Equal("stock.adjust.large_correction", Assert.Single(approvals.Details)!.ReasonCode);
    }

    [Fact]
    public async Task AnOrderOverTheCeiling_CarriesTheNumbersRatherThanASentence()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var approvals = new FakeApprovals();
        db.CurrentUser.UserId = Guid.NewGuid();

        // A user with no role falls back to the configured 10% discount ceiling, so 20% needs an approval.
        await Orders(db, approvals).CreateAsync(new CreateOrderRequest(
            f.Customer.Id, f.Branch.Id, f.Warehouse.Id,
            new[] { new CreateOrderItemRequest(f.Product.Id, 10, null) }, 200m, null, null));

        var details = Assert.Single(approvals.Details)!;

        Assert.Equal("order.discount.over_ceiling", details.ReasonCode);
        Assert.Equal("200.00", details.Facts!["discount"]);
        Assert.Equal("20", details.Facts["discountPercent"]);
        Assert.Equal("800.00", details.Facts["orderTotal"]);
        Assert.StartsWith("ORD-", details.Facts["orderNumber"]);
        Assert.Null(Assert.Single(approvals.Comments));
    }

    [Fact]
    public async Task ACancellationAfterConfirmation_KeepsOnlyThePersonsWords()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var approvals = new FakeApprovals();
        db.CurrentUser.UserId = Guid.NewGuid();
        var orders = Orders(db, approvals);

        var order = await orders.CreateAsync(new CreateOrderRequest(
            f.Customer.Id, f.Branch.Id, f.Warehouse.Id,
            new[] { new CreateOrderItemRequest(f.Product.Id, 10, null) }, null, null, null));
        await orders.ConfirmAsync(order.Id);

        await orders.CancelAsync(order.Id, new CancelOrderRequest("العميل غيّر رأيه"));

        // The reason the person typed reaches the approver unchanged, in whatever language they wrote it.
        Assert.Equal("العميل غيّر رأيه", Assert.Single(approvals.Comments));
        Assert.Equal("order.cancel.after_confirmation", Assert.Single(approvals.Details)!.ReasonCode);
    }

    [Fact]
    public async Task TheStoredRequest_ExposesTheCodeAndTheFactsThroughTheApi()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);

        // The requester has to exist as a row: the request joins to it.
        var requester = Guid.NewGuid();
        db.Context.Users.Add(new User
        {
            Id = requester, Email = "requester@erp.local", FullName = "Requester Person",
            PasswordHash = "x", IsActive = true
        });
        await db.Context.SaveChangesAsync();
        db.CurrentUser.UserId = requester;

        var service = Approvals(db);
        var created = await service.RequestAsync(nameof(StockItem), f.Product.Id, "stock.adjust", "{}", "noted",
            db.CurrentUser.UserId!.Value, Erp.Domain.Approvals.ApprovalRequirement.NotRequired,
            new Erp.Domain.Approvals.ApprovalDetails("stock.adjust.large_correction",
                new Dictionary<string, string?> { ["quantity"] = "-70", ["productSku"] = f.Product.Sku }));

        Assert.Equal("stock.adjust.large_correction", created.ReasonCode);
        Assert.Equal("-70", created.Details!["quantity"]);
        Assert.Equal(f.Product.Sku, created.Details["productSku"]);
        Assert.Equal("noted", created.Comments);
    }

    [Fact]
    public async Task ARowRaisedBeforeReasonCodesExisted_StillReturnsItsText()
    {
        using var db = new TestDb();
        var requester = Guid.NewGuid();
        db.Context.Users.Add(new User
        {
            Id = requester, Email = "legacy@erp.local", FullName = "Legacy Requester",
            PasswordHash = "x", IsActive = true
        });
        var approval = new ApprovalRequest
        {
            EntityType = nameof(StockItem), EntityId = Guid.NewGuid(), Action = "stock.adjust",
            RequestedByUserId = requester, Status = ApprovalStatus.Pending,
            Comments = "Adjustment of -70 on STA-1002 in CAI-W1"
        };
        db.Context.ApprovalRequests.Add(approval);
        await db.Context.SaveChangesAsync();

        db.CurrentUser.UserId = requester;
        var dto = await Approvals(db).GetByIdAsync(approval.Id);

        // Null code means "free text, show it as it stands": no migration was needed to keep old rows readable.
        Assert.Null(dto.ReasonCode);
        Assert.Null(dto.Details);
        Assert.Equal("Adjustment of -70 on STA-1002 in CAI-W1", dto.Comments);
    }
}

using Erp.Application.Common.Caching;
using Erp.Application.Common.Options;
using Erp.Application.Common.Security;
using Erp.Application.DTOs.Sales;
using Erp.Application.Services;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Erp.UnitTests.Services;

public class OrderServiceTests
{
    private static OrderService Build(
        TestDb db, FakeApprovals? approvals = null, FakeCache? cache = null, FakeBus? bus = null,
        ApprovalOptions? approvalOptions = null, FakeOrderRealtime? realtime = null) =>
        new(db.Uow, bus ?? new FakeBus(), cache ?? new FakeCache(), approvals ?? new FakeApprovals(),
            db.CurrentUser, db.OrderNumbers, new OrderAccessPolicy(db.Uow, db.CurrentUser),
            realtime ?? new FakeOrderRealtime(), Options.Create(approvalOptions ?? TestOptions.Approvals), db.Clock,
            NullLogger<OrderService>.Instance);

    private sealed record Fixture(Customer Customer, Branch Branch, Warehouse Warehouse, Product Product);

    private static async Task<Fixture> SeedAsync(TestDb db, int stock = 132, decimal unitPrice = 45m)
    {
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: stock);
        product.UnitPrice = unitPrice;
        var customer = new Customer { Name = "Nile Trading Co." };
        db.Context.Customers.Add(customer);
        await db.Context.SaveChangesAsync();
        return new Fixture(customer, branch, warehouse, product);
    }

    private static CreateOrderRequest Request(Fixture f, int quantity = 10, decimal? discount = null) =>
        new(f.Customer.Id, f.Branch.Id, f.Warehouse.Id,
            new[] { new CreateOrderItemRequest(f.Product.Id, quantity, null) }, discount, null, null);

    // ---- create --------------------------------------------------------------------------------

    [Fact]
    public async Task Create_ComputesTotalsAndTheNextOrderNumber()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db, unitPrice: 45m);
        var service = Build(db);

        var order = await service.CreateAsync(Request(f, quantity: 10));

        // The number now comes from the injected generator (a database sequence in production), so the
        // test pins the shape and the fact that it was allocated, not a number derived from a row count.
        Assert.Matches(@"^ORD-[A-Z0-9]+-\d{5}$", order.OrderNumber);
        Assert.Contains(order.OrderNumber, db.OrderNumbers.Issued);
        Assert.Equal(450m, order.SubTotal);
        Assert.Equal(450m, order.Total);
        Assert.Equal("Draft", order.Status);
        Assert.Single(order.Items);
        Assert.Equal(45m, order.Items[0].UnitPrice);
    }

    [Fact]
    public async Task Create_SecondOrderGetsADifferentNumber()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var service = Build(db);

        var first = await service.CreateAsync(Request(f, 1));
        var second = await service.CreateAsync(Request(f, 2));

        Assert.NotEqual(first.OrderNumber, second.OrderNumber);
        Assert.Equal(2, db.OrderNumbers.Issued.Distinct().Count());
    }

    [Fact]
    public async Task Create_WithNoItems_IsRejected()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);

        var ex = await Assert.ThrowsAsync<ValidationAppException>(() => Build(db).CreateAsync(
            new CreateOrderRequest(f.Customer.Id, f.Branch.Id, f.Warehouse.Id, Array.Empty<CreateOrderItemRequest>(), null, null, null)));

        Assert.True(ex.Errors.ContainsKey("Items"));
    }

    [Fact]
    public async Task Create_WithUnknownCustomer_IsRejected()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);

        var ex = await Assert.ThrowsAsync<ValidationAppException>(() => Build(db).CreateAsync(
            Request(f) with { CustomerId = Guid.NewGuid() }));

        Assert.True(ex.Errors.ContainsKey("CustomerId"));
    }

    [Fact]
    public async Task Create_WithUnknownProduct_IsRejected()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);

        var ex = await Assert.ThrowsAsync<ValidationAppException>(() => Build(db).CreateAsync(
            new CreateOrderRequest(f.Customer.Id, f.Branch.Id, f.Warehouse.Id,
                new[] { new CreateOrderItemRequest(Guid.NewGuid(), 1, null) }, null, null, null)));

        Assert.True(ex.Errors.ContainsKey("Items"));
    }

    [Fact]
    public async Task Create_WithAnInactiveProduct_IsRefused()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        f.Product.IsActive = false;
        await db.Context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<DomainException>(() => Build(db).CreateAsync(Request(f)));

        Assert.Equal("product_inactive", ex.Code);
    }

    [Fact]
    public async Task Create_WithoutAWarehouse_UsesTheBranchesActiveWarehouse()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var service = Build(db);

        var order = await service.CreateAsync(new CreateOrderRequest(
            f.Customer.Id, f.Branch.Id, null,
            new[] { new CreateOrderItemRequest(f.Product.Id, 1, null) }, null, null, null));

        Assert.Equal(f.Warehouse.Id, order.WarehouseId);
    }

    [Fact]
    public async Task Create_WithADiscountAboveTheThreshold_RaisesAnApprovalRequest()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db, unitPrice: 100m);
        var approvals = new FakeApprovals();

        var order = await Build(db, approvals).CreateAsync(Request(f, 10, discount: 150m));

        Assert.Equal(850m, order.Total);
        Assert.Single(approvals.Requested);
        Assert.Equal("order.discount", approvals.Requested[0].Action);
        Assert.Equal(order.Id, approvals.Requested[0].EntityId);
    }

    [Fact]
    public async Task Create_WithADiscountUnderTheThreshold_DoesNotRaiseAnApprovalRequest()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db, unitPrice: 100m);
        var approvals = new FakeApprovals();

        await Build(db, approvals).CreateAsync(Request(f, 10, discount: 10m));

        Assert.Empty(approvals.Requested);
    }

    [Fact]
    public async Task Create_PublishesAnOrderCreatedEvent()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var bus = new FakeBus();

        await Build(db, bus: bus).CreateAsync(Request(f));

        Assert.Contains(bus.Published, p => p.RoutingKey == "order.created");
    }

    // ---- confirm -------------------------------------------------------------------------------

    [Fact]
    public async Task Confirm_IssuesStockAndWritesAMovement()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db, stock: 132);
        var service = Build(db);
        var order = await service.CreateAsync(Request(f, 10));

        var confirmed = await service.ConfirmAsync(order.Id);

        Assert.Equal("Confirmed", confirmed.Status);
        Assert.NotNull(confirmed.ConfirmedAtUtc);

        var stock = await db.Context.StockItems.FirstAsync(s => s.ProductId == f.Product.Id && s.WarehouseId == f.Warehouse.Id);
        Assert.Equal(122, stock.Quantity);

        var movement = await db.Context.StockMovements.SingleAsync();
        Assert.Equal(-10, movement.Quantity);
        Assert.Equal(StockMovementType.Issue, movement.Type);
        Assert.Equal(order.OrderNumber, movement.Reference);
    }

    [Fact]
    public async Task Confirm_BeyondAvailableStock_IsRefusedAndStockIsUnchanged()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db, stock: 5);
        var service = Build(db);
        var order = await service.CreateAsync(Request(f, 10));

        var ex = await Assert.ThrowsAsync<DomainException>(() => service.ConfirmAsync(order.Id));

        Assert.Equal("insufficient_stock", ex.Code);
        Assert.Contains("available 5", ex.Message);
        Assert.Equal(5, (await db.Context.StockItems.FirstAsync()).Quantity);
        Assert.Equal(0, await db.Context.StockMovements.CountAsync());
    }

    [Fact]
    public async Task Confirm_WhenAnApprovalIsPending_IsRefused()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var service = Build(db);
        var order = await service.CreateAsync(Request(f));

        db.Context.ApprovalRequests.Add(new ApprovalRequest
        {
            EntityType = nameof(Order), EntityId = order.Id, Action = "order.discount",
            RequestedByUserId = Guid.NewGuid(), Status = ApprovalStatus.Pending
        });
        await db.Context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<ConflictException>(() => service.ConfirmAsync(order.Id));
        Assert.Contains("pending", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(132, (await db.Context.StockItems.FirstAsync()).Quantity);
    }

    [Fact]
    public async Task Confirm_Twice_IsRefused()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var service = Build(db);
        var order = await service.CreateAsync(Request(f));

        await service.ConfirmAsync(order.Id);
        var ex = await Assert.ThrowsAsync<DomainException>(() => service.ConfirmAsync(order.Id));

        Assert.Equal("invalid_order_transition", ex.Code);
    }

    [Fact]
    public async Task Confirm_WithoutAStockRow_IsRefused()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var service = Build(db);
        var order = await service.CreateAsync(Request(f));

        var stock = await db.Context.StockItems.FirstAsync();
        db.Context.StockItems.Remove(stock);
        await db.Context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<DomainException>(() => service.ConfirmAsync(order.Id));
        Assert.Equal("insufficient_stock", ex.Code);
    }

    // ---- cancel --------------------------------------------------------------------------------

    [Fact]
    public async Task Cancel_ADraftOrder_CancelsWithoutRestocking()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var service = Build(db);
        var order = await service.CreateAsync(Request(f));

        var result = await service.CancelAsync(order.Id, new CancelOrderRequest("customer changed their mind"));

        Assert.True(result.Cancelled);
        Assert.Null(result.Approval);
        Assert.Equal("Cancelled", result.Order!.Status);
        Assert.Equal("customer changed their mind", result.Order.CancellationReason);
        Assert.Equal(0, await db.Context.StockMovements.CountAsync());
    }

    [Fact]
    public async Task Cancel_WithoutAReason_IsRejected()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var service = Build(db);
        var order = await service.CreateAsync(Request(f));

        var ex = await Assert.ThrowsAsync<ValidationAppException>(() =>
            service.CancelAsync(order.Id, new CancelOrderRequest("   ")));

        Assert.True(ex.Errors.ContainsKey("reason"));
    }

    [Fact]
    public async Task Cancel_AfterConfirmation_IsQueuedForApprovalAndLeavesStockIssued()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db, stock: 100);
        var approvals = new FakeApprovals();
        var service = Build(db, approvals);
        var order = await service.CreateAsync(Request(f, 10));
        await service.ConfirmAsync(order.Id);

        var result = await service.CancelAsync(order.Id, new CancelOrderRequest("returned"));

        Assert.False(result.Cancelled);
        Assert.NotNull(result.Approval);
        Assert.Equal("order.cancel", result.Approval!.Action);
        Assert.Equal("Confirmed", result.Order!.Status);
        Assert.Equal(90, (await db.Context.StockItems.FirstAsync()).Quantity);
    }

    [Fact]
    public async Task Cancel_AfterConfirmation_WhenApprovalIsNotRequired_RestocksImmediately()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db, stock: 100);
        var options = new ApprovalOptions
        {
            StockAdjustmentThreshold = 50, DiscountThresholdPercent = 10,
            CancelAfterConfirmationRequiresApproval = false
        };
        var service = Build(db, approvalOptions: options);
        var order = await service.CreateAsync(Request(f, 10));
        await service.ConfirmAsync(order.Id);

        var result = await service.CancelAsync(order.Id, new CancelOrderRequest("returned"));

        Assert.True(result.Cancelled);
        Assert.Equal("Cancelled", result.Order!.Status);
        Assert.Equal(100, (await db.Context.StockItems.FirstAsync()).Quantity);
        var movement = await db.Context.StockMovements.SingleAsync(m => m.Type == StockMovementType.Return);
        Assert.Equal(10, movement.Quantity);
    }

    // ---- lifecycle -----------------------------------------------------------------------------

    [Fact]
    public async Task Ship_MovesAPaidOrderToShipped()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var service = Build(db);
        var order = await service.CreateAsync(Request(f));
        var tracked = await db.Context.Orders.FirstAsync(o => o.Id == order.Id);
        tracked.Transition(OrderStatus.Confirmed);
        tracked.Transition(OrderStatus.Paid);
        await db.Context.SaveChangesAsync();

        var shipped = await service.ShipAsync(order.Id);

        Assert.Equal("Shipped", shipped.Status);
    }

    [Fact]
    public async Task Ship_FromDraft_IsRefused()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var service = Build(db);
        var order = await service.CreateAsync(Request(f));

        var ex = await Assert.ThrowsAsync<DomainException>(() => service.ShipAsync(order.Id));
        Assert.Equal("invalid_order_transition", ex.Code);
    }

    [Fact]
    public async Task Complete_StampsTheCompletionTime()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var service = Build(db);
        var order = await service.CreateAsync(Request(f));
        var tracked = await db.Context.Orders.FirstAsync(o => o.Id == order.Id);
        tracked.Transition(OrderStatus.Confirmed);
        tracked.Transition(OrderStatus.Paid);
        tracked.Transition(OrderStatus.Shipped);
        await db.Context.SaveChangesAsync();

        var completed = await service.CompleteAsync(order.Id);

        Assert.Equal("Completed", completed.Status);
        Assert.Equal(db.Clock.GetUtcNow().UtcDateTime, completed.CompletedAtUtc);
    }

    // ---- reads ---------------------------------------------------------------------------------

    [Fact]
    public async Task GetById_Unknown_IsNotFound()
    {
        using var db = new TestDb();
        await Assert.ThrowsAsync<NotFoundException>(() => Build(db).GetByIdAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task GetPaged_FiltersByStatus()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var service = Build(db);
        var first = await service.CreateAsync(Request(f));
        await service.CreateAsync(Request(f));
        await service.ConfirmAsync(first.Id);

        var confirmed = await service.GetPagedAsync(new OrderQuery { Status = "confirmed" });
        var draft = await service.GetPagedAsync(new OrderQuery { Status = "Draft" });

        Assert.Single(confirmed.Items);
        Assert.Equal(first.Id, confirmed.Items[0].Id);
        Assert.Single(draft.Items);
    }

    [Fact]
    public async Task GetPaged_ForASalesperson_ListsOnlyTheOrdersTheyRaised()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);

        var salespersonId = Guid.NewGuid();
        db.CurrentUser.UserId = salespersonId;
        var mine = await Build(db).CreateAsync(Request(f, 1));

        db.CurrentUser.UserId = Guid.NewGuid();
        var someoneElses = await Build(db).CreateAsync(Request(f, 2));

        db.CurrentUser.UserId = salespersonId;
        db.CurrentUser.Roles = new[] { RoleNames.SalesAgent };
        var page = await Build(db).GetPagedAsync(new OrderQuery());

        // The scope is on the query, so the page and the count both come from the smaller set.
        Assert.Single(page.Items);
        Assert.Equal(mine.Id, page.Items[0].Id);
        Assert.Equal(1, page.TotalCount);
        Assert.DoesNotContain(page.Items, o => o.Id == someoneElses.Id);
    }

    [Fact]
    public async Task GetPaged_ForAnAccountantAndAnAuditor_ListsEveryOrder()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);

        db.CurrentUser.UserId = Guid.NewGuid();
        await Build(db).CreateAsync(Request(f, 1));
        db.CurrentUser.UserId = Guid.NewGuid();
        await Build(db).CreateAsync(Request(f, 2));

        // Reading the whole list is not a write right: the accountant and the auditor keep the list they had.
        foreach (var role in new[] { RoleNames.Accountant, RoleNames.Auditor })
        {
            db.CurrentUser.Roles = new[] { role };
            var page = await Build(db).GetPagedAsync(new OrderQuery());
            Assert.Equal(2, page.TotalCount);
            Assert.Equal(2, page.Items.Count);
        }
    }

    [Fact]
    public async Task GetPaged_WithAnUnknownStatus_IsRejected()
    {
        using var db = new TestDb();
        await Assert.ThrowsAsync<ValidationAppException>(() =>
            Build(db).GetPagedAsync(new OrderQuery { Status = "shipped-ish" }));
    }
}

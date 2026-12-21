using Erp.Application.Common.Options;
using Erp.Application.Common.Sales;
using Erp.Application.Common.Security;
using Erp.Application.DTOs.Governance;
using Erp.Application.Interfaces;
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

/// <summary>
/// Editing and deleting an order, which the API did not have at all: what a draft may become, who may change
/// which order, and what is refused once the order has left draft because stock and money have moved.
/// </summary>
public class OrderEditDeleteTests
{
    private const decimal UnitPrice = 100m;

    private sealed record Fixture(
        User Sales, User OtherSales, User Manager, User Admin,
        Branch Cairo, Branch Alexandria, Warehouse CairoWarehouse, Warehouse AlexandriaWarehouse,
        Product CairoProduct, Product AlexandriaProduct, Customer Customer);

    private static OrderService Orders(TestDb db, IApprovalService? approvals = null, FakeOrderRealtime? realtime = null) =>
        new(db.Uow, new FakeBus(), new FakeCache(), approvals ?? new FakeApprovals(), db.CurrentUser, db.OrderNumbers,
            new OrderAccessPolicy(db.Uow, db.CurrentUser), realtime ?? new FakeOrderRealtime(),
            Options.Create(TestOptions.Approvals), db.Clock, NullLogger<OrderService>.Instance);

    private static ApprovalService RealApprovals(TestDb db) =>
        new(db.Uow, new FakeNotifications(), new FakeBus(), db.CurrentUser, new FakeCache(), db.Clock,
            NullLogger<ApprovalService>.Instance);

    private static async Task<Fixture> SeedAsync(TestDb db)
    {
        // The seeded roles as the company confirmed them, so the ceiling rule has real numbers to work with.
        var salesRole = new Role
        {
            Name = RoleNames.SalesAgent, ApprovalLevel = 10, MaxDiscountPercent = 5m, MaxOrderTotal = 5000m
        };
        var managerRole = new Role
        {
            Name = RoleNames.BranchManager, ApprovalLevel = 20, MaxDiscountPercent = 15m, MaxOrderTotal = 50000m
        };
        var decide = new Permission { Code = Permissions.Approvals.Decide, Group = "Governance" };
        db.Context.Permissions.Add(decide);

        foreach (var role in new[] { salesRole, managerRole })
            role.RolePermissions.Add(new RolePermission { Role = role, Permission = decide });

        db.Context.Roles.AddRange(salesRole, managerRole, new Role { Name = RoleNames.Admin, ApprovalLevel = 40 });
        await db.Context.SaveChangesAsync();

        var sales = await db.SeedUserAsync("sales@test.local", "Sales123!", RoleNames.SalesAgent);
        var otherSales = await db.SeedUserAsync("sales2@test.local", "Sales234!", RoleNames.SalesAgent);
        var manager = await db.SeedUserAsync("manager@test.local", "Manager123!", RoleNames.BranchManager);
        var admin = await db.SeedUserAsync("admin@test.local", "ChangeMe-Development-Only-1", RoleNames.Admin);

        var cairo = await db.SeedBranchAsync("CAI");
        var (cairoProduct, cairoWarehouse) = await db.SeedProductAsync(cairo, stock: 1000);
        cairoProduct.UnitPrice = UnitPrice;

        var alexandria = await db.SeedBranchAsync("ALX");
        var (alexandriaProduct, alexandriaWarehouse) = await db.SeedProductAsync(alexandria, stock: 1000);
        alexandriaProduct.UnitPrice = UnitPrice;

        // The manager runs Cairo. This is the record that makes "their branch" mean something.
        db.Context.Employees.Add(new Employee
        {
            EmployeeNumber = "EMP-MGR", FullName = "Branch Manager", BranchId = cairo.Id, UserId = manager.Id,
            Position = "Branch Manager", HireDate = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Salary = 20000m
        });

        var customer = new Customer { Name = "Nile Trading Co." };
        db.Context.Customers.Add(customer);
        await db.Context.SaveChangesAsync();

        return new Fixture(sales, otherSales, manager, admin, cairo, alexandria, cairoWarehouse,
            alexandriaWarehouse, cairoProduct, alexandriaProduct, customer);
    }

    private static void ActAs(TestDb db, User user, params string[] roles)
    {
        db.CurrentUser.UserId = user.Id;
        db.CurrentUser.Roles = roles;
    }

    private static CreateOrderRequest CreateOrder(Fixture f, int quantity = 10, decimal? discount = null) =>
        new(f.Customer.Id, f.Cairo.Id, f.CairoWarehouse.Id,
            new[] { new CreateOrderItemRequest(f.CairoProduct.Id, quantity, null) }, discount, null, "first pass");

    private static UpdateOrderRequest EditOrder(
        Fixture f, int quantity = 10, decimal? unitPrice = null, decimal? discount = null, string? notes = null,
        IReadOnlyList<UpdateOrderItemRequest>? items = null, Guid? branchId = null, Guid? warehouseId = null) =>
        new(f.Customer.Id, branchId ?? f.Cairo.Id, warehouseId ?? f.CairoWarehouse.Id,
            items ?? new[] { new UpdateOrderItemRequest(null, f.CairoProduct.Id, quantity, unitPrice) },
            discount, null, notes);

    // ---- the draft path ------------------------------------------------------------------------

    [Fact]
    public async Task ASalesperson_EditsTheirOwnDraftAndTheTotalsFollow()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);

        var order = await Orders(db).CreateAsync(CreateOrder(f, quantity: 10));
        Assert.Equal(1000m, order.Total);

        var edited = await Orders(db).UpdateAsync(order.Id, EditOrder(f, quantity: 4, discount: 20m, notes: "fixed"));

        Assert.Equal(400m, edited.SubTotal);
        Assert.Equal(20m, edited.Discount);
        Assert.Equal(380m, edited.Total);
        Assert.Equal("fixed", edited.Notes);
        Assert.Single(edited.Items);
        Assert.Equal(4, edited.Items[0].Quantity);
    }

    [Fact]
    public async Task AnEdit_IsInTheAuditTrailWithBeforeAndAfterValues()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);

        var order = await Orders(db).CreateAsync(CreateOrder(f, quantity: 10));
        await Orders(db).UpdateAsync(order.Id, EditOrder(f, quantity: 4));

        var audit = await db.Context.AuditLogs.AsNoTracking()
            .Where(a => a.EntityName == nameof(Order) && a.EntityId == order.Id.ToString() && a.Action == "Update")
            .OrderByDescending(a => a.Timestamp)
            .FirstAsync();

        Assert.Contains("\"SubTotal\"", audit.OldValuesJson);
        Assert.Contains("\"SubTotal\"", audit.NewValuesJson);
        // 1,000 before, 400 after: the two figures the change is really about.
        Assert.Contains("1000", audit.OldValuesJson);
        Assert.Contains("400", audit.NewValuesJson);
    }

    [Fact]
    public async Task AnEdit_ReplacesTheLinesAndTheRemovedLineKeepsItsHistory()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);

        var order = await Orders(db).CreateAsync(CreateOrder(f, quantity: 10));
        var originalLineId = order.Items[0].Id;

        // One new line replaces the old one, in a single edit.
        var edited = await Orders(db).UpdateAsync(order.Id, EditOrder(f, items: new[]
        {
            new UpdateOrderItemRequest(null, f.CairoProduct.Id, 2, 150m)
        }));

        Assert.Single(edited.Items);
        Assert.Equal(300m, edited.Total);

        var removed = await db.Context.OrderItems.IgnoreQueryFilters()
            .FirstAsync(i => i.Id == originalLineId);
        Assert.True(removed.IsDeleted);

        var lineAudit = await db.Context.AuditLogs.AsNoTracking()
            .Where(a => a.EntityName == nameof(OrderItem) && a.EntityId == originalLineId.ToString() && a.Action == "Delete")
            .FirstOrDefaultAsync();

        Assert.NotNull(lineAudit);
        Assert.Contains("\"Quantity\"", lineAudit!.OldValuesJson);
        // The stored keys are the entity's own property names; the audit screen camelCases them for
        // translation, so the row itself is what a reader of the trail sees.
        Assert.Contains("\"IsDeleted\":true", lineAudit.NewValuesJson!.Replace(" ", string.Empty));
    }

    [Fact]
    public async Task ASalesperson_CannotEditAnOrderTheyDidNotRaise()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);
        var order = await Orders(db).CreateAsync(CreateOrder(f));

        ActAs(db, f.OtherSales, RoleNames.SalesAgent);
        var refusal = await Assert.ThrowsAsync<ForbiddenException>(
            () => Orders(db).UpdateAsync(order.Id, EditOrder(f, quantity: 1)));

        Assert.Equal(OrderRefusals.NotOwnedCode, refusal.Code);
        Assert.Equal(OrderRefusals.NotOwned, refusal.Message);
    }

    [Fact]
    public async Task AnOrderPastDraft_IsRefusedAndPointedAtCancel()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);
        var order = await Orders(db).CreateAsync(CreateOrder(f, quantity: 1));
        await Orders(db).ConfirmAsync(order.Id);

        var refusal = await Assert.ThrowsAsync<DomainException>(
            () => Orders(db).UpdateAsync(order.Id, EditOrder(f, quantity: 2)));

        Assert.Equal(OrderRefusals.NotEditableCode, refusal.Code);
        Assert.Equal(OrderRefusals.NotEditable, refusal.Message);
        Assert.Contains("الإلغاء", refusal.Message);
    }

    // ---- who reaches what ---------------------------------------------------------------------

    [Fact]
    public async Task ABranchManager_EditsAnOrderInTheirBranchAndNotOneInAnother()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);

        var cairoOrder = await Orders(db).CreateAsync(CreateOrder(f, quantity: 10));
        var alexandriaOrder = await Orders(db).CreateAsync(new CreateOrderRequest(
            f.Customer.Id, f.Alexandria.Id, f.AlexandriaWarehouse.Id,
            new[] { new CreateOrderItemRequest(f.AlexandriaProduct.Id, 5, null) }, null, null, null));

        ActAs(db, f.Manager, RoleNames.BranchManager);

        var edited = await Orders(db).UpdateAsync(cairoOrder.Id, EditOrder(f, quantity: 3));
        Assert.Equal(300m, edited.Total);

        var refusal = await Assert.ThrowsAsync<ForbiddenException>(
            () => Orders(db).UpdateAsync(alexandriaOrder.Id, EditOrder(f, quantity: 3)));

        Assert.Equal(OrderRefusals.OutOfBranchCode, refusal.Code);
        Assert.Equal(OrderRefusals.OutOfBranch, refusal.Message);
    }

    [Fact]
    public async Task AnAdministrator_EditsAnyOrderAnywhere()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);

        var order = await Orders(db).CreateAsync(new CreateOrderRequest(
            f.Customer.Id, f.Alexandria.Id, f.AlexandriaWarehouse.Id,
            new[] { new CreateOrderItemRequest(f.AlexandriaProduct.Id, 5, null) }, null, null, null));

        ActAs(db, f.Admin, RoleNames.Admin);

        var edited = await Orders(db).UpdateAsync(order.Id, new UpdateOrderRequest(
            f.Customer.Id, f.Alexandria.Id, f.AlexandriaWarehouse.Id,
            new[] { new UpdateOrderItemRequest(null, f.AlexandriaProduct.Id, 6, null) }, null, null, null));

        Assert.Equal(600m, edited.Total);
    }

    [Fact]
    public async Task ABranchManagerWithNoBranchOnRecord_ManagesOnlyTheirOwnOrders()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);
        var order = await Orders(db).CreateAsync(CreateOrder(f));

        // A manager account with no employee record: nothing says which branch they run.
        var unassigned = await db.SeedUserAsync("float@test.local", "Float123!", RoleNames.BranchManager);
        ActAs(db, unassigned, RoleNames.BranchManager);

        var refusal = await Assert.ThrowsAsync<ForbiddenException>(
            () => Orders(db).UpdateAsync(order.Id, EditOrder(f, quantity: 1)));

        Assert.Equal(OrderRefusals.OutOfBranchCode, refusal.Code);
    }

    // ---- delete --------------------------------------------------------------------------------

    [Fact]
    public async Task DeletingADraft_SoftDeletesItAndKeepsTheHistoryReadable()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);
        var order = await Orders(db).CreateAsync(CreateOrder(f, quantity: 3));

        await Orders(db).DeleteAsync(order.Id);

        // Gone from every read...
        await Assert.ThrowsAsync<NotFoundException>(() => Orders(db).GetByIdAsync(order.Id));

        // ...but still a row, marked deleted, with its lines.
        var row = await db.Context.Orders.IgnoreQueryFilters().FirstAsync(o => o.Id == order.Id);
        Assert.True(row.IsDeleted);
        Assert.NotNull(row.DeletedAt);

        var lines = await db.Context.OrderItems.IgnoreQueryFilters()
            .Where(i => i.OrderId == order.Id).ToListAsync();
        Assert.All(lines, line => Assert.True(line.IsDeleted));

        // The audit row carries the order as it was and as it now stands, so the contents survive the delete.
        var audit = await db.Context.AuditLogs.AsNoTracking()
            .Where(a => a.EntityName == nameof(Order) && a.EntityId == order.Id.ToString() && a.Action == "Delete")
            .FirstAsync();

        Assert.Contains(order.OrderNumber, audit.OldValuesJson);
        Assert.Contains("\"Total\":300", audit.OldValuesJson);
        Assert.Contains("\"IsDeleted\":true", audit.NewValuesJson!.Replace(" ", string.Empty));
        Assert.Contains("\"DeletedAt\"", audit.NewValuesJson!.Replace(" ", string.Empty));
    }

    [Fact]
    public async Task DeletingAnOrderPastDraft_IsRefused()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);
        var order = await Orders(db).CreateAsync(CreateOrder(f, quantity: 1));
        await Orders(db).ConfirmAsync(order.Id);

        var refusal = await Assert.ThrowsAsync<DomainException>(() => Orders(db).DeleteAsync(order.Id));

        Assert.Equal(OrderRefusals.NotDeletableCode, refusal.Code);
        Assert.Equal(OrderRefusals.NotDeletable, refusal.Message);
        Assert.Contains("الحذف", refusal.Message);
    }

    [Fact]
    public async Task DeletingAnOrderWhoseStockAlreadyMoved_IsRefusedEvenIfItLooksLikeADraft()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);
        var order = await Orders(db).CreateAsync(CreateOrder(f, quantity: 2));

        // A movement that names this order, while its status still says draft: deleting it would orphan the
        // movement and leave the shelf and the ledger disagreeing.
        db.Context.StockMovements.Add(new StockMovement
        {
            ProductId = f.CairoProduct.Id, WarehouseId = f.CairoWarehouse.Id, Quantity = -2,
            Type = StockMovementType.Issue, Reference = order.OrderNumber, OccurredAt = db.Clock.Now.UtcDateTime
        });
        await db.Context.SaveChangesAsync();

        var refusal = await Assert.ThrowsAsync<DomainException>(() => Orders(db).DeleteAsync(order.Id));

        Assert.Equal(OrderRefusals.StockIssuedCode, refusal.Code);
    }

    [Fact]
    public async Task DeletingAnOrderWithRecordedMoney_IsRefused()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);
        var order = await Orders(db).CreateAsync(CreateOrder(f, quantity: 1));

        db.Context.Payments.Add(new Payment
        {
            OrderId = order.Id, Amount = 50m, Method = PaymentMethod.Cash, Status = PaymentStatus.Completed,
            PaidAtUtc = db.Clock.Now.UtcDateTime
        });
        await db.Context.SaveChangesAsync();

        var refusal = await Assert.ThrowsAsync<DomainException>(() => Orders(db).DeleteAsync(order.Id));

        Assert.Equal(OrderRefusals.PaymentsRecordedCode, refusal.Code);
    }

    [Fact]
    public async Task ASalesperson_CannotDeleteAnOrderTheyDidNotRaise()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);
        var order = await Orders(db).CreateAsync(CreateOrder(f));

        ActAs(db, f.OtherSales, RoleNames.SalesAgent);
        var refusal = await Assert.ThrowsAsync<ForbiddenException>(() => Orders(db).DeleteAsync(order.Id));

        Assert.Equal(OrderRefusals.NotOwnedCode, refusal.Code);
    }

    // ---- the ceiling still applies to an edit ---------------------------------------------------

    [Fact]
    public async Task AnEditThatGoesOverTheCeiling_RaisesAnApprovalRequest()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);
        var approvals = new FakeApprovals();

        // Inside the salesperson's 5% and 5,000.
        var order = await Orders(db, approvals).CreateAsync(CreateOrder(f, quantity: 10, discount: 0m));
        Assert.Empty(approvals.Requested);

        // 60 off 1,000 is 6%: over the salesperson's ceiling, inside the branch manager's.
        await Orders(db, approvals).UpdateAsync(order.Id, EditOrder(f, quantity: 10, discount: 60m));

        var request = Assert.Single(approvals.Requested);
        Assert.Equal("order.discount", request.Action);
    }

    [Fact]
    public async Task ARejectedCeiling_StopsBlockingOnceTheOrderItselfChanges()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);

        // 6% off 1,000: escalated to the branch manager, who rejects it.
        var order = await Orders(db, RealApprovals(db)).CreateAsync(CreateOrder(f, quantity: 10, discount: 60m));
        var request = await db.Context.ApprovalRequests.AsNoTracking().FirstAsync(a => a.EntityId == order.Id);

        ActAs(db, f.Manager, RoleNames.BranchManager);
        await RealApprovals(db).RejectAsync(request.Id, new DecideApprovalRequest("too deep"));

        // Rejecting is not a softer approval: the order as it stands cannot be confirmed.
        ActAs(db, f.Sales, RoleNames.SalesAgent);
        await Assert.ThrowsAsync<ConflictException>(() => Orders(db, RealApprovals(db)).ConfirmAsync(order.Id));

        // The rejection asked for a change. Once the order changes, the decision is about an order that no
        // longer exists and the corrected one goes through.
        await Orders(db, RealApprovals(db)).UpdateAsync(order.Id, EditOrder(f, quantity: 10, discount: 0m));

        var confirmed = await Orders(db, RealApprovals(db)).ConfirmAsync(order.Id);
        Assert.Equal("Confirmed", confirmed.Status);
    }

    // ---- the push ------------------------------------------------------------------------------

    [Fact]
    public async Task AStatusChange_IsPushedWithTheRowAndTheFactsToTranslate()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);
        var realtime = new FakeOrderRealtime();

        var order = await Orders(db, realtime: realtime).CreateAsync(CreateOrder(f, quantity: 2));
        await Orders(db, realtime: realtime).ConfirmAsync(order.Id);

        var push = realtime.Last!;
        Assert.Equal("status", push.Change);
        Assert.Equal("order.status.changed", push.ReasonCode);
        Assert.Equal("Draft", push.PreviousStatus);
        Assert.Equal("Confirmed", push.Status);
        Assert.Equal(200m, push.Total);
        Assert.Equal(order.BranchId, push.BranchId);
        Assert.Equal("Confirmed", push.Details["toStatus"]);
        Assert.Equal("Draft", push.Details["fromStatus"]);
    }

    [Fact]
    public async Task AnEditAndADelete_ArePushedAsTheirOwnChanges()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        ActAs(db, f.Sales, RoleNames.SalesAgent);
        var realtime = new FakeOrderRealtime();

        var order = await Orders(db, realtime: realtime).CreateAsync(CreateOrder(f, quantity: 2));
        Assert.Equal("created", realtime.Last!.Change);

        await Orders(db, realtime: realtime).UpdateAsync(order.Id, EditOrder(f, quantity: 5));
        Assert.Equal("updated", realtime.Last!.Change);
        Assert.Equal("order.updated", realtime.Last!.ReasonCode);
        Assert.Equal(500m, realtime.Last!.Total);

        await Orders(db, realtime: realtime).DeleteAsync(order.Id);
        Assert.Equal("deleted", realtime.Last!.Change);
        Assert.Equal("order.deleted", realtime.Last!.ReasonCode);
    }
}

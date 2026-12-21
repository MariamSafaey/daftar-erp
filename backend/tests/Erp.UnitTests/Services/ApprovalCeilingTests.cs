using Erp.Application.Common.Security;
using Erp.Application.DTOs.Governance;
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
/// The ceiling rule against the real services and a real DbContext: which orders need an approval, who it
/// escalates to, what happens when the roles screen edits a ceiling, and who is allowed to decide.
///
/// The roles here are called "Salesperson", "Branch manager" and "General manager", not the seeded
/// SalesAgent/BranchManager/GeneralManager, because the rule must come from the role record and not from a
/// name the code knows.
/// </summary>
public class ApprovalCeilingTests
{
    private const decimal UnitPrice = 100m;

    private sealed record Fixture(
        Role Sales, Role Branch, Role General,
        User SalesUser, User BranchUser, User GeneralUser,
        Customer Customer, Branch BranchEntity, Warehouse Warehouse, Product Product);

    private static OrderService Orders(TestDb db, FakeApprovals approvals) =>
        new(db.Uow, new FakeBus(), new FakeCache(), approvals, db.CurrentUser, db.OrderNumbers,
            new OrderAccessPolicy(db.Uow, db.CurrentUser), new FakeOrderRealtime(),
            Options.Create(TestOptions.Approvals), db.Clock, NullLogger<OrderService>.Instance);

    /// <summary>An order path wired to the real approval service, so the request row really is written.</summary>
    private static OrderService OrdersWithRealApprovals(TestDb db) =>
        new(db.Uow, new FakeBus(), new FakeCache(), Approvals(db), db.CurrentUser, db.OrderNumbers,
            new OrderAccessPolicy(db.Uow, db.CurrentUser), new FakeOrderRealtime(),
            Options.Create(TestOptions.Approvals), db.Clock, NullLogger<OrderService>.Instance);

    private static ApprovalService Approvals(TestDb db) =>
        new(db.Uow, new FakeNotifications(), new FakeBus(), db.CurrentUser, new FakeCache(), db.Clock,
            NullLogger<ApprovalService>.Instance);

    private static async Task<Fixture> SeedAsync(TestDb db)
    {
        var decide = new Permission { Code = Permissions.Approvals.Decide, Group = "Governance" };
        db.Context.Permissions.Add(decide);

        var sales = new Role { Name = "Salesperson", ApprovalLevel = 10, MaxDiscountPercent = 5m, MaxOrderTotal = 5000m };
        var branch = new Role { Name = "Branch manager", ApprovalLevel = 20, MaxDiscountPercent = 15m, MaxOrderTotal = 50000m };
        var general = new Role { Name = "General manager", ApprovalLevel = 30 };

        foreach (var role in new[] { sales, branch, general })
            role.RolePermissions.Add(new RolePermission { Role = role, Permission = decide });

        db.Context.Roles.AddRange(sales, branch, general);
        await db.Context.SaveChangesAsync();

        var salesUser = await db.SeedUserAsync("sales@test.local", "Sales123!", "Salesperson");
        var branchUser = await db.SeedUserAsync("branch@test.local", "Branch123!", "Branch manager");
        var generalUser = await db.SeedUserAsync("general@test.local", "General123!", "General manager");

        var branchEntity = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branchEntity, stock: 1000);
        product.UnitPrice = UnitPrice;

        var customer = new Customer { Name = "Nile Trading Co." };
        db.Context.Customers.Add(customer);
        await db.Context.SaveChangesAsync();

        return new Fixture(sales, branch, general, salesUser, branchUser, generalUser,
            customer, branchEntity, warehouse, product);
    }

    private static CreateOrderRequest Order(Fixture f, int quantity, decimal? discount = null) =>
        new(f.Customer.Id, f.BranchEntity.Id, f.Warehouse.Id,
            new[] { new CreateOrderItemRequest(f.Product.Id, quantity, null) }, discount, null, null);

    // ---- inside the ceiling --------------------------------------------------------------------

    [Fact]
    public async Task Order_InsideTheSalespersonsCeiling_GoesThroughWithoutAnApproval()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var approvals = new FakeApprovals();
        db.CurrentUser.UserId = f.SalesUser.Id;

        // 4% off 4,000 is inside 5% and 5,000.
        var order = await Orders(db, approvals).CreateAsync(Order(f, quantity: 40, discount: 160m));

        Assert.Equal(3840m, order.Total);
        Assert.Empty(approvals.Requested);
    }

    [Fact]
    public async Task Order_AboveTheDiscountCeiling_EscalatesToTheBranchManager()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var approvals = new FakeApprovals();
        db.CurrentUser.UserId = f.SalesUser.Id;

        // 6% off 1,000: over the salesperson's 5%, inside the branch manager's 15%.
        await Orders(db, approvals).CreateAsync(Order(f, quantity: 10, discount: 60m));

        var request = Assert.Single(approvals.Requested);
        Assert.Equal("order.discount", request.Action);
        Assert.Equal(f.Branch.ApprovalLevel, Assert.Single(approvals.Requirements).RequiredApprovalLevel);
    }

    [Fact]
    public async Task Order_AboveTheTotalCeiling_EscalatesEvenWithNoDiscount()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var approvals = new FakeApprovals();
        db.CurrentUser.UserId = f.SalesUser.Id;

        // 6,000 against a 5,000 ceiling, no discount at all.
        var order = await Orders(db, approvals).CreateAsync(Order(f, quantity: 60));

        Assert.Equal(6000m, order.Total);
        Assert.Equal("order.total", Assert.Single(approvals.Requested).Action);
        Assert.Equal(f.Branch.ApprovalLevel, Assert.Single(approvals.Requirements).RequiredApprovalLevel);
    }

    [Fact]
    public async Task Order_AboveTheBranchManagersCeiling_EscalatesToTheGeneralManager()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var approvals = new FakeApprovals();
        db.CurrentUser.UserId = f.BranchUser.Id;

        // 60,000 is over the branch manager's 50,000.
        await Orders(db, approvals).CreateAsync(Order(f, quantity: 600));

        Assert.Equal(f.General.ApprovalLevel, Assert.Single(approvals.Requirements).RequiredApprovalLevel);
    }

    [Fact]
    public async Task Order_ForTheGeneralManager_NeedsNoApprovalAtAll()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var approvals = new FakeApprovals();
        db.CurrentUser.UserId = f.GeneralUser.Id;

        // 40% off 60,000: over every ceiling below, and the general manager has none.
        await Orders(db, approvals).CreateAsync(Order(f, quantity: 600, discount: 24000m));

        Assert.Empty(approvals.Requested);
    }

    // ---- the ceiling is data -------------------------------------------------------------------

    [Fact]
    public async Task EditingARoleCeiling_ChangesTheVeryNextOrder()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var approvals = new FakeApprovals();
        db.CurrentUser.UserId = f.SalesUser.Id;
        var orders = Orders(db, approvals);

        // Before: 6% escalates.
        await orders.CreateAsync(Order(f, quantity: 10, discount: 60m));
        Assert.Single(approvals.Requested);

        // The company decides its salespeople may now give up to 20% on their own.
        var role = await db.Context.Roles.FirstAsync(r => r.Name == "Salesperson");
        role.SetCeiling(20m, 5000m, role.ApprovalLevel);
        await db.Context.SaveChangesAsync();

        // After: the same 6% goes straight through, with no restart and no cache to wait on.
        await orders.CreateAsync(Order(f, quantity: 10, discount: 60m));
        Assert.Single(approvals.Requested);
    }

    [Fact]
    public async Task LoweringTheBranchManagersCeiling_SendsTheOrderPastThemToTheGeneralManager()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var approvals = new FakeApprovals();
        db.CurrentUser.UserId = f.SalesUser.Id;
        var orders = Orders(db, approvals);

        await orders.CreateAsync(Order(f, quantity: 10, discount: 60m));
        Assert.Equal(f.Branch.ApprovalLevel, approvals.Requirements[^1].RequiredApprovalLevel);

        // The branch manager may no longer approve a 6% discount either.
        var role = await db.Context.Roles.FirstAsync(r => r.Name == "Branch manager");
        role.SetCeiling(4m, 50000m, role.ApprovalLevel);
        await db.Context.SaveChangesAsync();

        await orders.CreateAsync(Order(f, quantity: 10, discount: 60m));
        Assert.Equal(f.General.ApprovalLevel, approvals.Requirements[^1].RequiredApprovalLevel);
    }

    [Fact]
    public async Task ARequestAlreadyWaiting_KeepsTheLevelItWasRaisedAt()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        var approvals = new FakeApprovals();
        db.CurrentUser.UserId = f.SalesUser.Id;

        var order = await OrdersWithRealApprovals(db).CreateAsync(Order(f, quantity: 10, discount: 60m));
        var stored = await db.Context.ApprovalRequests.FirstAsync(a => a.EntityId == order.Id);
        Assert.Equal(f.Branch.ApprovalLevel, stored.RequiredApprovalLevel);

        // A ceiling edited afterwards must not move a decision that is already in somebody's queue.
        var role = await db.Context.Roles.FirstAsync(r => r.Name == "Branch manager");
        role.SetCeiling(1m, 1000m, role.ApprovalLevel);
        await db.Context.SaveChangesAsync();

        Assert.Equal(f.Branch.ApprovalLevel,
            (await db.Context.ApprovalRequests.FirstAsync(a => a.EntityId == order.Id)).RequiredApprovalLevel);
    }

    // ---- who may decide ------------------------------------------------------------------------

    [Fact]
    public async Task AnApprovalCannotBeDecidedBySomeoneBelowTheRequiredLevel()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        db.CurrentUser.UserId = f.SalesUser.Id;

        var order = await OrdersWithRealApprovals(db).CreateAsync(Order(f, quantity: 600));
        var approval = await db.Context.ApprovalRequests.FirstAsync(a => a.EntityId == order.Id);
        Assert.Equal(f.General.ApprovalLevel, approval.RequiredApprovalLevel);

        // The branch manager is below the general manager and cannot decide it, either way.
        db.CurrentUser.UserId = f.BranchUser.Id;
        var service = Approvals(db);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.ApproveAsync(approval.Id, new DecideApprovalRequest("I'll sign it off")));
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.RejectAsync(approval.Id, new DecideApprovalRequest("no")));

        db.Context.ChangeTracker.Clear();
        Assert.Equal(ApprovalStatus.Pending,
            (await db.Context.ApprovalRequests.FirstAsync(a => a.Id == approval.Id)).Status);

        // The general manager decides it.
        db.CurrentUser.UserId = f.GeneralUser.Id;
        var decided = await Approvals(db).ApproveAsync(approval.Id, new DecideApprovalRequest("approved"));

        Assert.Equal("Approved", decided.Status);
        Assert.Equal(f.GeneralUser.Id, decided.ReviewedByUserId);
    }

    [Fact]
    public async Task AnApprovalAtTheBranchLevel_IsDecidedByTheBranchManager()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        db.CurrentUser.UserId = f.SalesUser.Id;

        var order = await OrdersWithRealApprovals(db).CreateAsync(Order(f, quantity: 10, discount: 60m));
        var approval = await db.Context.ApprovalRequests.FirstAsync(a => a.EntityId == order.Id);

        db.CurrentUser.UserId = f.BranchUser.Id;
        var decided = await Approvals(db).ApproveAsync(approval.Id, new DecideApprovalRequest("within my limit"));

        Assert.Equal("Approved", decided.Status);
        Assert.Equal(f.BranchUser.Id, decided.ReviewedByUserId);
    }

    [Fact]
    public async Task TheRequestSaysWhoItIsWaitingOn()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        db.CurrentUser.UserId = f.SalesUser.Id;

        var order = await OrdersWithRealApprovals(db).CreateAsync(Order(f, quantity: 600));
        var approval = await db.Context.ApprovalRequests.FirstAsync(a => a.EntityId == order.Id);

        // As the branch manager: not mine to decide, and it names the general manager as the one who can.
        db.CurrentUser.UserId = f.BranchUser.Id;
        var forBranch = await Approvals(db).GetByIdAsync(approval.Id);
        Assert.False(forBranch.CanDecide);
        Assert.Contains("General manager", forBranch.AwaitingRoles!);

        // As the general manager: mine.
        db.CurrentUser.UserId = f.GeneralUser.Id;
        var forGeneral = await Approvals(db).GetByIdAsync(approval.Id);
        Assert.True(forGeneral.CanDecide);
    }

    [Fact]
    public async Task TheApproversInbox_OnlyShowsWhatTheCallerMayDecide()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        db.CurrentUser.UserId = f.SalesUser.Id;

        var orders = OrdersWithRealApprovals(db);
        await orders.CreateAsync(Order(f, quantity: 10, discount: 60m));   // branch level
        await orders.CreateAsync(Order(f, quantity: 600));                // general level

        db.CurrentUser.UserId = f.BranchUser.Id;
        var branchInbox = await Approvals(db).GetPagedAsync(new ApprovalQuery { AwaitingMe = true });
        Assert.Single(branchInbox.Items);

        db.CurrentUser.UserId = f.GeneralUser.Id;
        var generalInbox = await Approvals(db).GetPagedAsync(new ApprovalQuery { AwaitingMe = true });
        Assert.Equal(2, generalInbox.Items.Count);
    }

    [Fact]
    public async Task ARejectedCeilingApproval_KeepsTheOrderFromBeingConfirmed()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        db.CurrentUser.UserId = f.SalesUser.Id;
        var orders = OrdersWithRealApprovals(db);

        // 6% is over the salesperson's 5% but inside the branch manager's 15%, so the branch manager decides.
        var order = await orders.CreateAsync(Order(f, quantity: 10, discount: 60m));
        var approval = await db.Context.ApprovalRequests.FirstAsync(a => a.EntityId == order.Id);

        db.CurrentUser.UserId = f.BranchUser.Id;
        await Approvals(db).RejectAsync(approval.Id, new DecideApprovalRequest("too deep a discount"));

        // Rejecting must not be a softer way of letting the order through.
        var ex = await Assert.ThrowsAsync<ConflictException>(() => orders.ConfirmAsync(order.Id));
        Assert.Contains("rejected", ex.Message, StringComparison.OrdinalIgnoreCase);

        db.Context.ChangeTracker.Clear();
        Assert.Equal(1000, (await db.Context.StockItems.FirstAsync()).Quantity);
        Assert.Equal(OrderStatus.Draft, (await db.Context.Orders.FirstAsync(o => o.Id == order.Id)).Status);
    }

    [Fact]
    public async Task AnOrderWithAnApprovalPending_CannotBeConfirmedUntilItIsDecided()
    {
        using var db = new TestDb();
        var f = await SeedAsync(db);
        db.CurrentUser.UserId = f.SalesUser.Id;
        var orders = OrdersWithRealApprovals(db);

        var order = await orders.CreateAsync(Order(f, quantity: 600));

        var ex = await Assert.ThrowsAsync<ConflictException>(() => orders.ConfirmAsync(order.Id));
        Assert.Contains("pending", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}

using System.Text.Json;
using Erp.Application.Common.Approvals;
using Erp.Application.Common.Caching;
using Erp.Application.DTOs.Governance;
using Erp.Application.Services;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Erp.UnitTests.Services;

public class ApprovalServiceTests
{
    private static ApprovalService Build(
        TestDb db, FakeNotifications? notifications = null, FakeBus? bus = null, FakeCache? cache = null) =>
        new(db.Uow, notifications ?? new FakeNotifications(), bus ?? new FakeBus(), db.CurrentUser,
            cache ?? new FakeCache(), db.Clock, NullLogger<ApprovalService>.Instance);

    private static string StockPayload(Product product, Warehouse warehouse, int quantity) =>
        JsonSerializer.Serialize(new StockAdjustmentPayload(
            product.Id, warehouse.Id, quantity, StockMovementType.Adjustment, "COR-1", "damage report"));

    /// <summary>The requester and reviewer are required relations, so both have to exist as rows.</summary>
    private static async Task<Guid> SeedUserAsync(TestDb db, string fullName = "Requester Person")
    {
        var id = Guid.NewGuid();
        db.Context.Users.Add(new User
        {
            Id = id,
            Email = $"user-{id:N}@erp.local",
            FullName = fullName,
            PasswordHash = "not-a-real-hash",
            IsActive = true
        });
        await db.Context.SaveChangesAsync();
        return id;
    }

    private static async Task<ApprovalRequest> SeedApprovalAsync(
        TestDb db, string action, string entityType = nameof(StockItem), Guid? entityId = null,
        string? payload = null, ApprovalStatus status = ApprovalStatus.Pending, Guid? requesterId = null)
    {
        var requester = requesterId ?? await SeedUserAsync(db);
        var approval = new ApprovalRequest
        {
            EntityType = entityType,
            EntityId = entityId ?? Guid.NewGuid(),
            Action = action,
            PayloadJson = payload,
            Status = status,
            RequestedByUserId = requester,
            Comments = "raised in a test"
        };
        db.Context.ApprovalRequests.Add(approval);
        await db.Context.SaveChangesAsync();
        return approval;
    }

    // ---- raising -------------------------------------------------------------------------------

    [Fact]
    public async Task Request_CreatesAPendingRequestAndNotifiesApprovers()
    {
        using var db = new TestDb();
        var notifications = new FakeNotifications();
        var bus = new FakeBus();
        var requester = await SeedUserAsync(db);
        db.CurrentUser.UserId = requester;
        var service = Build(db, notifications, bus);

        var approval = await service.RequestAsync("StockItem", Guid.NewGuid(), "stock.adjust", "{}", "please check",
            requester);

        Assert.Equal("Pending", approval.Status);
        Assert.Equal(requester, approval.RequestedByUserId);
        Assert.Equal("Requester Person", approval.RequestedByName);
        Assert.Single(notifications.SentToRoles);
        Assert.Contains("Admin", notifications.SentToRoles[0].Roles);
        Assert.Contains("BranchManager", notifications.SentToRoles[0].Roles);
        Assert.Contains(bus.Published, p => p.RoutingKey == "approval.requested");
    }

    [Fact]
    public async Task Request_WithoutAnAuthenticatedUser_IsRefused()
    {
        using var db = new TestDb();
        db.CurrentUser.UserId = null;

        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            Build(db).CreateAsync(new CreateApprovalRequest("StockItem", Guid.NewGuid(), "stock.adjust", null, null)));
    }

    [Fact]
    public async Task Request_WithoutAnEntityTypeOrAction_IsRejected()
    {
        using var db = new TestDb();

        await Assert.ThrowsAsync<ValidationAppException>(() =>
            Build(db).CreateAsync(new CreateApprovalRequest("  ", Guid.NewGuid(), "", null, null)));
    }

    // ---- stock adjustments ---------------------------------------------------------------------

    [Fact]
    public async Task Approve_StockAdjustment_MovesStockAndRecordsTheMovement()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 100);
        var requester = await SeedUserAsync(db);
        var reviewer = await SeedUserAsync(db, "Branch Manager");
        db.CurrentUser.UserId = requester;
        var notifications = new FakeNotifications();
        var cache = new FakeCache();
        await cache.SetAsync(CacheKeys.StockByWarehouse(warehouse.Id), new object());
        var service = Build(db, notifications, cache: cache);

        var approval = await service.RequestAsync(nameof(StockItem), product.Id, "stock.adjust",
            StockPayload(product, warehouse, -60), "damage", requester);

        db.CurrentUser.UserId = reviewer;
        var decided = await service.ApproveAsync(approval.Id, new DecideApprovalRequest("checked the damage report"));

        Assert.Equal("Approved", decided.Status);
        Assert.Equal(reviewer, decided.ReviewedByUserId);
        Assert.NotNull(decided.ReviewedAtUtc);
        Assert.Equal("checked the damage report", decided.DecisionComments);

        var stock = await db.Context.StockItems.FirstAsync();
        Assert.Equal(40, stock.Quantity);

        var movement = await db.Context.StockMovements.SingleAsync();
        Assert.Equal(-60, movement.Quantity);
        Assert.Equal(StockMovementType.Adjustment, movement.Type);

        Assert.Contains(notifications.Sent, n => n.UserId == requester);
        Assert.False(cache.Contains(CacheKeys.StockByWarehouse(warehouse.Id)));
    }

    [Fact]
    public async Task Approve_TheSameRequestTwice_IsRefused()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 100);
        var service = Build(db);
        var approval = await SeedApprovalAsync(db, "stock.adjust", payload: StockPayload(product, warehouse, -10));
        db.CurrentUser.UserId = await SeedUserAsync(db, "Approver");

        await service.ApproveAsync(approval.Id, new DecideApprovalRequest("ok"));
        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            service.ApproveAsync(approval.Id, new DecideApprovalRequest("again")));

        Assert.Contains("already approved", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(90, (await db.Context.StockItems.FirstAsync()).Quantity);
    }

    [Fact]
    public async Task Approve_YourOwnRequest_IsRefusedBeforeAnythingIsCommitted()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 100);
        var requester = await SeedUserAsync(db);
        db.CurrentUser.UserId = requester;
        var service = Build(db);
        var approval = await SeedApprovalAsync(db, "stock.adjust", payload: StockPayload(product, warehouse, -60),
            requesterId: requester);

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            service.ApproveAsync(approval.Id, new DecideApprovalRequest("self")));

        Assert.Equal("self_approval", ex.Code);

        db.Context.ChangeTracker.Clear();
        Assert.Equal(100, (await db.Context.StockItems.FirstAsync()).Quantity);
        Assert.Equal(0, await db.Context.StockMovements.CountAsync());
        Assert.Equal(ApprovalStatus.Pending, (await db.Context.ApprovalRequests.FirstAsync()).Status);
    }

    [Fact]
    public async Task Reject_LeavesStockAloneAndNotifiesTheRequester()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 100);
        var notifications = new FakeNotifications();
        var service = Build(db, notifications);
        var approval = await SeedApprovalAsync(db, "stock.adjust", payload: StockPayload(product, warehouse, -60));
        db.CurrentUser.UserId = await SeedUserAsync(db, "Approver");

        var decided = await service.RejectAsync(approval.Id, new DecideApprovalRequest("no damage report attached"));

        Assert.Equal("Rejected", decided.Status);
        Assert.Equal(100, (await db.Context.StockItems.FirstAsync()).Quantity);
        Assert.Equal(0, await db.Context.StockMovements.CountAsync());
        Assert.Contains(notifications.Sent, n => n.Title.Contains("rejected"));
    }

    [Fact]
    public async Task Approve_AStockAdjustmentWithoutAPayload_IsRefused()
    {
        using var db = new TestDb();
        var service = Build(db);
        var approval = await SeedApprovalAsync(db, "stock.adjust", payload: null);
        db.CurrentUser.UserId = await SeedUserAsync(db, "Approver");

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            service.ApproveAsync(approval.Id, new DecideApprovalRequest("ok")));

        Assert.Equal("approval_payload_missing", ex.Code);
    }

    [Fact]
    public async Task Approve_WithNoRegisteredHandler_IsRefused()
    {
        using var db = new TestDb();
        var service = Build(db);
        var approval = await SeedApprovalAsync(db, "invoice.void");
        db.CurrentUser.UserId = await SeedUserAsync(db, "Approver");

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            service.ApproveAsync(approval.Id, new DecideApprovalRequest("ok")));

        Assert.Equal("approval_action_unsupported", ex.Code);
    }

    // ---- order actions -------------------------------------------------------------------------

    [Fact]
    public async Task Approve_OrderCancellation_RestocksTheOrder()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 90);
        var order = new Order
        {
            OrderNumber = "ORD-202612-00009", CustomerId = Guid.NewGuid(),
            BranchId = branch.Id, WarehouseId = warehouse.Id
        };
        order.AddItem(product.Id, 10, 45m);
        order.Transition(OrderStatus.Confirmed);
        db.Context.Orders.Add(order);
        await db.Context.SaveChangesAsync();

        var service = Build(db);
        var approval = await SeedApprovalAsync(db, "order.cancel", nameof(Order), order.Id,
            JsonSerializer.Serialize(new OrderCancellationPayload("customer returned the goods")));
        db.CurrentUser.UserId = await SeedUserAsync(db, "Approver");

        await service.ApproveAsync(approval.Id, new DecideApprovalRequest("approved"));

        var reloaded = await db.Context.Orders.FirstAsync(o => o.Id == order.Id);
        Assert.Equal(OrderStatus.Cancelled, reloaded.Status);
        Assert.Equal("customer returned the goods", reloaded.CancellationReason);
        Assert.Equal(100, (await db.Context.StockItems.FirstAsync()).Quantity);
        var movement = await db.Context.StockMovements.SingleAsync(m => m.Type == StockMovementType.Return);
        Assert.Equal(10, movement.Quantity);
    }

    [Fact]
    public async Task Approve_OrderDiscount_OnlyUnblocksTheOrder()
    {
        using var db = new TestDb();
        var service = Build(db);
        var approval = await SeedApprovalAsync(db, "order.discount", nameof(Order), Guid.NewGuid(), "{\"discount\":150}");
        db.CurrentUser.UserId = await SeedUserAsync(db, "Approver");

        var decided = await service.ApproveAsync(approval.Id, new DecideApprovalRequest("commercially fine"));

        Assert.Equal("Approved", decided.Status);
        Assert.Equal(0, await db.Context.StockMovements.CountAsync());
    }

    // ---- reads ---------------------------------------------------------------------------------

    [Fact]
    public async Task GetPaged_FiltersByStatusAndEntityType()
    {
        using var db = new TestDb();
        await SeedApprovalAsync(db, "stock.adjust");
        await SeedApprovalAsync(db, "order.cancel", nameof(Order));
        await SeedApprovalAsync(db, "stock.adjust", status: ApprovalStatus.Approved);
        var service = Build(db);

        var pending = await service.GetPagedAsync(new ApprovalQuery { Status = "pending" });
        var pendingStock = await service.GetPagedAsync(new ApprovalQuery { Status = "Pending", EntityType = "StockItem" });
        var approved = await service.GetPagedAsync(new ApprovalQuery { Status = "approved" });

        Assert.Equal(2, pending.TotalCount);
        Assert.Single(pendingStock.Items);
        Assert.Single(approved.Items);
    }

    [Fact]
    public async Task GetPaged_WithAnUnknownStatus_IsRejected()
    {
        using var db = new TestDb();

        await Assert.ThrowsAsync<ValidationAppException>(() =>
            Build(db).GetPagedAsync(new ApprovalQuery { Status = "almost-approved" }));
    }

    [Fact]
    public async Task GetById_Unknown_IsNotFound()
    {
        using var db = new TestDb();
        await Assert.ThrowsAsync<NotFoundException>(() => Build(db).GetByIdAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Approve_UnknownRequest_IsNotFound()
    {
        using var db = new TestDb();
        db.CurrentUser.UserId = await SeedUserAsync(db, "Approver");

        await Assert.ThrowsAsync<NotFoundException>(() =>
            Build(db).ApproveAsync(Guid.NewGuid(), new DecideApprovalRequest("ok")));
    }

    [Fact]
    public async Task Decide_PublishesADecidedEvent()
    {
        using var db = new TestDb();
        var bus = new FakeBus();
        var service = Build(db, bus: bus);
        var approval = await SeedApprovalAsync(db, "order.discount", nameof(Order), Guid.NewGuid(), "{}");
        db.CurrentUser.UserId = await SeedUserAsync(db, "Approver");

        await service.ApproveAsync(approval.Id, new DecideApprovalRequest("ok"));

        Assert.Contains(bus.Published, p => p.RoutingKey == "approval.decided");
    }
}

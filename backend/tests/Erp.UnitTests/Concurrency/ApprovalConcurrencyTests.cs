using System.Text.Json;
using Erp.Application.Common.Approvals;
using Erp.Application.Common.Interfaces;
using Erp.Application.DTOs.Governance;
using Erp.Application.Services;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Erp.UnitTests.Concurrency;

/// <summary>
/// Finding 03: a double approval applied the queued stock adjustment twice.
///
/// These run on SQLite, a real relational engine with real transactions and real UPDATE statements, not
/// on the in-memory provider that let the defect through. The provider limit is stated rather than hidden:
/// SQLite has no <c>rowversion</c>, so the guard proven here is the Status concurrency token inside a real
/// transaction. The SQL Server row version column is pinned separately in SqlServerModelTests.
/// </summary>
public class ApprovalConcurrencyTests
{
    private static ApprovalService Build(IUnitOfWork uow, ICurrentUserService currentUser, TimeProvider clock) =>
        new(uow, new FakeNotifications(), new FakeBus(), currentUser, new FakeCache(), clock,
            NullLogger<ApprovalService>.Instance);

    private static string StockPayload(Product product, Warehouse warehouse, int quantity) =>
        JsonSerializer.Serialize(new StockAdjustmentPayload(
            product.Id, warehouse.Id, quantity, StockMovementType.Adjustment, "COR-1", "damage report"));

    private static async Task<(Product Product, Warehouse Warehouse)> SeedProductAsync(SqliteTestDb db)
    {
        var branch = await db.SeedBranchAsync();
        return await db.SeedProductAsync(branch, stock: 100);
    }

    [Fact]
    public async Task DecidingTheSameRequestTwice_AppliesTheStockAdjustmentOnce()
    {
        using var db = new SqliteTestDb();
        var (product, warehouse) = await SeedProductAsync(db);
        var requester = await db.SeedUserAsync("Requester");
        var firstManager = await db.SeedUserAsync("First Manager");
        var secondManager = await db.SeedUserAsync("Second Manager");

        Guid approvalId;
        await using (var seed = db.NewContext())
        {
            var approval = new ApprovalRequest
            {
                EntityType = nameof(StockItem),
                EntityId = Guid.NewGuid(),
                Action = "stock.adjust",
                RequestedByUserId = requester.Id,
                Status = ApprovalStatus.Pending,
                PayloadJson = StockPayload(product, warehouse, 50)
            };
            seed.ApprovalRequests.Add(approval);
            await seed.SaveChangesAsync();
            approvalId = approval.Id;
        }

        var (contextA, uowA) = db.NewUnitOfWork(new FakeCurrentUser { UserId = firstManager.Id }, new TestClock());
        var (contextB, uowB) = db.NewUnitOfWork(new FakeCurrentUser { UserId = secondManager.Id }, new TestClock());

        await using (contextA)
        await using (contextB)
        {
            var first = await Build(uowA, new FakeCurrentUser { UserId = firstManager.Id }, new TestClock())
                .ApproveAsync(approvalId, new DecideApprovalRequest("agreed"));
            Assert.Equal("Approved", first.Status);

            // The second manager presses Approve on the same request.
            var conflict = await Assert.ThrowsAsync<ConflictException>(() =>
                Build(uowB, new FakeCurrentUser { UserId = secondManager.Id }, new TestClock())
                    .ApproveAsync(approvalId, new DecideApprovalRequest("agreed too")));

            Assert.Contains("decided", conflict.Message, StringComparison.OrdinalIgnoreCase);
        }

        await using var verify = db.NewContext();
        var stock = await verify.StockItems.SingleAsync(s => s.ProductId == product.Id && s.WarehouseId == warehouse.Id);
        Assert.Equal(150, stock.Quantity);                     // 100 + 50, not 100 + 50 + 50
        Assert.Equal(1, await verify.StockMovements.CountAsync(m => m.ProductId == product.Id));
    }

    /// <summary>
    /// The deterministic half of the same guarantee, with the race forced rather than hoped for: the second
    /// writer loaded the request while it was still Pending, so its copy is stale by the time it saves.
    /// </summary>
    [Fact]
    public async Task AStaleCopyOfTheRequest_CannotOverwriteADecision()
    {
        using var db = new SqliteTestDb();
        var requester = await db.SeedUserAsync("Requester");
        var firstManager = await db.SeedUserAsync("First Manager");
        var secondManager = await db.SeedUserAsync("Second Manager");

        Guid approvalId;
        await using (var seed = db.NewContext())
        {
            var approval = new ApprovalRequest
            {
                EntityType = nameof(Order),
                EntityId = Guid.NewGuid(),
                Action = "order.discount",
                RequestedByUserId = requester.Id,
                Status = ApprovalStatus.Pending
            };
            seed.ApprovalRequests.Add(approval);
            await seed.SaveChangesAsync();
            approvalId = approval.Id;
        }

        await using var firstContext = db.NewContext();
        await using var secondContext = db.NewContext();

        // Both managers load the request while it is still Pending.
        var firstCopy = await firstContext.ApprovalRequests.SingleAsync(a => a.Id == approvalId);
        var secondCopy = await secondContext.ApprovalRequests.SingleAsync(a => a.Id == approvalId);
        Assert.Equal(ApprovalStatus.Pending, firstCopy.Status);
        Assert.Equal(ApprovalStatus.Pending, secondCopy.Status);

        firstCopy.Approve(firstManager.Id, "yes", DateTime.UtcNow);
        await firstContext.SaveChangesAsync();

        secondCopy.Approve(secondManager.Id, "yes too", DateTime.UtcNow);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => secondContext.SaveChangesAsync());

        await using var verify = db.NewContext();
        var stored = await verify.ApprovalRequests.SingleAsync(a => a.Id == approvalId);
        Assert.Equal(ApprovalStatus.Approved, stored.Status);
        Assert.Equal(firstManager.Id, stored.ReviewedByUserId);
    }

    /// <summary>
    /// The audit asked for the update to carry <c>WHERE Status = Pending</c>, not only a version check.
    /// This reads the statement the provider actually sent.
    /// </summary>
    [Fact]
    public async Task TheDecisionUpdateStatement_IsGuardedByStatusPending()
    {
        using var db = new SqliteTestDb();
        var requester = await db.SeedUserAsync("Requester");
        var manager = await db.SeedUserAsync("Manager");

        Guid approvalId;
        await using (var seed = db.NewContext())
        {
            var approval = new ApprovalRequest
            {
                EntityType = nameof(Order),
                EntityId = Guid.NewGuid(),
                Action = "order.discount",
                RequestedByUserId = requester.Id,
                Status = ApprovalStatus.Pending
            };
            seed.ApprovalRequests.Add(approval);
            await seed.SaveChangesAsync();
            approvalId = approval.Id;
        }

        var commands = new List<string>();
        await using var context = db.NewContext(options => options
            .LogTo(message => { lock (commands) commands.Add(message); },
                new[] { RelationalEventId.CommandExecuted }, LogLevel.Information)
            .EnableSensitiveDataLogging());

        var tracked = await context.ApprovalRequests.SingleAsync(a => a.Id == approvalId);
        tracked.Approve(manager.Id, "ok", DateTime.UtcNow);
        await context.SaveChangesAsync();

        string update;
        lock (commands)
        {
            update = commands.Single(c => c.Contains("UPDATE \"ApprovalRequests\"", StringComparison.Ordinal));
        }

        // The SET clause always names Status; the guard has to be in the WHERE clause.
        var where = update[update.IndexOf("WHERE", StringComparison.Ordinal)..];
        Assert.Contains("\"Status\" = @", where, StringComparison.Ordinal);
        Assert.Contains("\"Id\" = @", where, StringComparison.Ordinal);
    }

    /// <summary>
    /// Two managers pressing Approve at the same moment, each on its own connection and its own transaction.
    /// Exactly one decision lands and the stock moves once, whichever of the two guards stops the loser.
    /// </summary>
    [Fact]
    public async Task TwoApproversPressingAtTheSameMoment_ApplyTheAdjustmentOnce()
    {
        using var db = new SqliteTestDb();
        var (product, warehouse) = await SeedProductAsync(db);
        var requester = await db.SeedUserAsync("Requester");
        var firstManager = await db.SeedUserAsync("First Manager");
        var secondManager = await db.SeedUserAsync("Second Manager");

        Guid approvalId;
        await using (var seed = db.NewContext())
        {
            var approval = new ApprovalRequest
            {
                EntityType = nameof(StockItem),
                EntityId = Guid.NewGuid(),
                Action = "stock.adjust",
                RequestedByUserId = requester.Id,
                Status = ApprovalStatus.Pending,
                PayloadJson = StockPayload(product, warehouse, 50)
            };
            seed.ApprovalRequests.Add(approval);
            await seed.SaveChangesAsync();
            approvalId = approval.Id;
        }

        using var gate = new Barrier(2);
        var succeeded = 0;
        var rejected = 0;

        async Task DecideAsync(Guid reviewerId)
        {
            var (context, uow) = db.NewUnitOfWork(new FakeCurrentUser { UserId = reviewerId }, new TestClock());
            await using (context)
            {
                var service = Build(uow, new FakeCurrentUser { UserId = reviewerId }, new TestClock());
                gate.SignalAndWait();
                try
                {
                    await service.ApproveAsync(approvalId, new DecideApprovalRequest("approved"));
                    Interlocked.Increment(ref succeeded);
                }
                catch (Exception ex) when (ex is ConflictException or DbUpdateException)
                {
                    // Losing the race must be a refusal the caller can understand, never a second apply.
                    Interlocked.Increment(ref rejected);
                }
            }
        }

        await Task.WhenAll(
            Task.Run(() => DecideAsync(firstManager.Id)),
            Task.Run(() => DecideAsync(secondManager.Id)));

        Assert.Equal(1, succeeded);
        Assert.Equal(1, rejected);

        await using var verify = db.NewContext();
        var stock = await verify.StockItems.SingleAsync(s => s.ProductId == product.Id && s.WarehouseId == warehouse.Id);
        Assert.Equal(150, stock.Quantity);
        Assert.Equal(1, await verify.StockMovements.CountAsync(m => m.ProductId == product.Id));
    }
}

using Erp.Application.Common.Caching;
using Erp.Application.Common.Options;
using Erp.Application.DTOs.Catalog;
using Erp.Application.Services;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Erp.UnitTests.Services;

public class StockServiceTests
{
    private static StockService Build(TestDb db, FakeApprovals? approvals = null, FakeCache? cache = null) =>
        new(db.Uow, cache ?? new FakeCache(), approvals ?? new FakeApprovals(), db.CurrentUser,
            Options.Create(TestOptions.Approvals), NullLogger<StockService>.Instance);

    private static async Task<Warehouse> AddWarehouseAsync(TestDb db, Branch branch, string code)
    {
        var warehouse = new Warehouse { Code = code, Name = $"{code} store", BranchId = branch.Id };
        db.Context.Warehouses.Add(warehouse);
        await db.Context.SaveChangesAsync();
        return warehouse;
    }

    // ---- adjustments ---------------------------------------------------------------------------

    [Fact]
    public async Task Adjustment_WithinThreshold_AppliesAndRecordsMovement()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 100);
        var service = Build(db);

        var result = await service.AdjustAsync(new AdjustStockRequest(
            product.Id, warehouse.Id, 15, StockMovementType.Receipt, "PO-1", "delivery"));

        Assert.True(result.Applied);
        Assert.Null(result.Approval);
        Assert.NotNull(result.Movement);
        Assert.Equal(15, result.Movement!.Quantity);
        Assert.Equal("Receipt", result.Movement.Type);
        Assert.Equal("PO-1", result.Movement.Reference);

        var stock = await db.Context.StockItems.FirstAsync(s => s.ProductId == product.Id);
        Assert.Equal(115, stock.Quantity);
        Assert.Equal(1, await db.Context.StockMovements.CountAsync());
    }

    [Fact]
    public async Task Adjustment_AboveThreshold_QueuesApprovalAndLeavesStockAlone()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 100);
        var approvals = new FakeApprovals();
        var service = Build(db, approvals);

        var result = await service.AdjustAsync(new AdjustStockRequest(
            product.Id, warehouse.Id, -60, StockMovementType.Adjustment, null, "damage"));

        Assert.False(result.Applied);
        Assert.Null(result.Movement);
        Assert.NotNull(result.Approval);
        Assert.Equal("Pending", result.Approval!.Status);
        Assert.Equal("stock.adjust", result.Approval.Action);
        Assert.Single(approvals.Requested);

        var stock = await db.Context.StockItems.FirstAsync(s => s.ProductId == product.Id);
        Assert.Equal(100, stock.Quantity);
        Assert.Equal(0, await db.Context.StockMovements.CountAsync());
    }

    [Fact]
    public async Task Adjustment_ExactlyAtThreshold_AppliesWithoutApproval()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 100);
        var approvals = new FakeApprovals();
        var service = Build(db, approvals);

        var result = await service.AdjustAsync(new AdjustStockRequest(
            product.Id, warehouse.Id, -50, StockMovementType.Adjustment, null, null));

        Assert.True(result.Applied);
        Assert.Empty(approvals.Requested);
        Assert.Equal(50, (await db.Context.StockItems.FirstAsync()).Quantity);
    }

    [Fact]
    public async Task Adjustment_ReceiptAboveThreshold_IsNotQueuedForApproval()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 0);
        var approvals = new FakeApprovals();
        var service = Build(db, approvals);

        var result = await service.AdjustAsync(new AdjustStockRequest(
            product.Id, warehouse.Id, 500, StockMovementType.Receipt, null, null));

        Assert.True(result.Applied);
        Assert.Empty(approvals.Requested);
        Assert.Equal(500, (await db.Context.StockItems.FirstAsync()).Quantity);
    }

    [Fact]
    public async Task Adjustment_ZeroQuantity_IsRejected()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch);

        var ex = await Assert.ThrowsAsync<ValidationAppException>(() =>
            Build(db).AdjustAsync(new AdjustStockRequest(product.Id, warehouse.Id, 0, StockMovementType.Adjustment, null, null)));

        Assert.True(ex.Errors.ContainsKey("Quantity"));
    }

    [Fact]
    public async Task Adjustment_WithTransferType_IsRejectedWithAPointerToTheTransferEndpoint()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch);

        var ex = await Assert.ThrowsAsync<ValidationAppException>(() =>
            Build(db).AdjustAsync(new AdjustStockRequest(product.Id, warehouse.Id, 5, StockMovementType.Transfer, null, null)));

        Assert.Contains("transfers", ex.Errors["Type"][0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Adjustment_UnknownProduct_IsRejected()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (_, warehouse) = await db.SeedProductAsync(branch);

        var ex = await Assert.ThrowsAsync<ValidationAppException>(() =>
            Build(db).AdjustAsync(new AdjustStockRequest(Guid.NewGuid(), warehouse.Id, 5, StockMovementType.Receipt, null, null)));

        Assert.True(ex.Errors.ContainsKey("ProductId"));
    }

    [Fact]
    public async Task Adjustment_UnknownWarehouse_IsRejected()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, _) = await db.SeedProductAsync(branch);

        var ex = await Assert.ThrowsAsync<ValidationAppException>(() =>
            Build(db).AdjustAsync(new AdjustStockRequest(product.Id, Guid.NewGuid(), 5, StockMovementType.Receipt, null, null)));

        Assert.True(ex.Errors.ContainsKey("WarehouseId"));
    }

    [Fact]
    public async Task Adjustment_BelowZero_IsRefusedAndStockIsUnchanged()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 100);

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            Build(db).AdjustAsync(new AdjustStockRequest(product.Id, warehouse.Id, -150, StockMovementType.Issue, null, null)));

        Assert.Equal("insufficient_stock", ex.Code);
        Assert.Contains("available 100", ex.Message);
        Assert.Equal(100, (await db.Context.StockItems.FirstAsync()).Quantity);
        Assert.Equal(0, await db.Context.StockMovements.CountAsync());
    }

    [Fact]
    public async Task Adjustment_IntoAWarehouseWithNoStockRow_CreatesTheRow()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, _) = await db.SeedProductAsync(branch, stock: 10);
        var second = await AddWarehouseAsync(db, branch, "CAI-W2");
        var service = Build(db);

        var result = await service.AdjustAsync(new AdjustStockRequest(
            product.Id, second.Id, 7, StockMovementType.Receipt, null, null));

        Assert.True(result.Applied);
        var created = await db.Context.StockItems.FirstAsync(s => s.WarehouseId == second.Id);
        Assert.Equal(7, created.Quantity);
    }

    // ---- transfers -----------------------------------------------------------------------------

    [Fact]
    public async Task Transfer_WritesTwoMovementsAndMovesTheQuantity()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, from) = await db.SeedProductAsync(branch, stock: 100);
        var to = await AddWarehouseAsync(db, branch, "CAI-W2");
        var service = Build(db);

        var movements = await service.TransferAsync(new TransferStockRequest(product.Id, from.Id, to.Id, 40, "rebalance"));

        Assert.Equal(2, movements.Count);
        Assert.Contains(movements, m => m.WarehouseId == from.Id && m.Quantity == -40);
        Assert.Contains(movements, m => m.WarehouseId == to.Id && m.Quantity == 40);
        Assert.All(movements, m => Assert.Equal("Transfer", m.Type));

        var source = await db.Context.StockItems.FirstAsync(s => s.WarehouseId == from.Id);
        var destination = await db.Context.StockItems.FirstAsync(s => s.WarehouseId == to.Id);
        Assert.Equal(60, source.Quantity);
        Assert.Equal(40, destination.Quantity);
        Assert.Equal(2, await db.Context.StockMovements.CountAsync());
    }

    [Fact]
    public async Task Transfer_BeyondAvailableStock_IsRefusedAndNothingMoves()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, from) = await db.SeedProductAsync(branch, stock: 30);
        var to = await AddWarehouseAsync(db, branch, "CAI-W2");

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            Build(db).TransferAsync(new TransferStockRequest(product.Id, from.Id, to.Id, 31, null)));

        Assert.Equal("insufficient_stock", ex.Code);
        Assert.Equal(30, (await db.Context.StockItems.FirstAsync(s => s.WarehouseId == from.Id)).Quantity);
        Assert.False(await db.Context.StockItems.AnyAsync(s => s.WarehouseId == to.Id));
        Assert.Equal(0, await db.Context.StockMovements.CountAsync());
    }

    [Fact]
    public async Task Transfer_ToTheSameWarehouse_IsRejected()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 10);

        var ex = await Assert.ThrowsAsync<ValidationAppException>(() =>
            Build(db).TransferAsync(new TransferStockRequest(product.Id, warehouse.Id, warehouse.Id, 5, null)));

        Assert.True(ex.Errors.ContainsKey("ToWarehouseId"));
    }

    [Fact]
    public async Task Transfer_WithZeroQuantity_IsRejected()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, from) = await db.SeedProductAsync(branch, stock: 10);
        var to = await AddWarehouseAsync(db, branch, "CAI-W2");

        var ex = await Assert.ThrowsAsync<ValidationAppException>(() =>
            Build(db).TransferAsync(new TransferStockRequest(product.Id, from.Id, to.Id, 0, null)));

        Assert.True(ex.Errors.ContainsKey("Quantity"));
    }

    [Fact]
    public async Task Transfer_FromAWarehouseThatNeverHeldTheProduct_IsRefused()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, from) = await db.SeedProductAsync(branch, stock: 10);
        var to = await AddWarehouseAsync(db, branch, "CAI-W2");

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            Build(db).TransferAsync(new TransferStockRequest(product.Id, to.Id, from.Id, 1, null)));

        Assert.Equal("stock_not_found", ex.Code);
        Assert.Equal(10, (await db.Context.StockItems.FirstAsync(s => s.WarehouseId == from.Id)).Quantity);
    }

    // ---- reads ---------------------------------------------------------------------------------

    [Fact]
    public async Task Levels_FilterByWarehouseAndLowStock()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 3, reorderLevel: 5);
        var second = await AddWarehouseAsync(db, branch, "CAI-W2");
        db.Context.StockItems.Add(new StockItem { ProductId = product.Id, WarehouseId = second.Id, Quantity = 40 });
        await db.Context.SaveChangesAsync();
        var service = Build(db);

        var low = await service.GetLevelsAsync(new StockQuery { LowOnly = true });
        Assert.Single(low.Items);
        Assert.Equal(warehouse.Id, low.Items[0].WarehouseId);
        Assert.True(low.Items[0].BelowReorderLevel);

        var forSecond = await service.GetLevelsAsync(new StockQuery { WarehouseId = second.Id });
        Assert.Single(forSecond.Items);
        Assert.Equal(40, forSecond.Items[0].Quantity);
    }

    [Fact]
    public async Task Levels_SearchMatchesSkuAndName()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, _) = await db.SeedProductAsync(branch, stock: 10);
        var service = Build(db);

        var bySku = await service.GetLevelsAsync(new StockQuery { Search = product.Sku[..6] });
        Assert.Single(bySku.Items);

        var byName = await service.GetLevelsAsync(new StockQuery { Search = "test product" });
        Assert.Single(byName.Items);

        var none = await service.GetLevelsAsync(new StockQuery { Search = "nothing-matches" });
        Assert.Empty(none.Items);
    }

    [Fact]
    public async Task Movements_AreFilteredByProductAndNewestFirst()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 100);
        var service = Build(db);

        await service.AdjustAsync(new AdjustStockRequest(product.Id, warehouse.Id, 1, StockMovementType.Receipt, "first", null));
        await service.AdjustAsync(new AdjustStockRequest(product.Id, warehouse.Id, 2, StockMovementType.Receipt, "second", null));

        var page = await service.GetMovementsAsync(new StockMovementQuery { ProductId = product.Id });

        Assert.Equal(2, page.TotalCount);
        Assert.Equal("second", page.Items[0].Reference);
        Assert.Equal("first", page.Items[1].Reference);
    }

    [Fact]
    public async Task Adjustment_InvalidatesTheCachedStockPage()
    {
        using var db = new TestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 10);
        var cache = new FakeCache();
        await cache.SetAsync(CacheKeys.StockByWarehouse(warehouse.Id), new object());
        await cache.SetAsync(CacheKeys.Product(product.Id), new object());

        await Build(db, cache: cache).AdjustAsync(new AdjustStockRequest(
            product.Id, warehouse.Id, 5, StockMovementType.Receipt, null, null));

        Assert.False(cache.Contains(CacheKeys.StockByWarehouse(warehouse.Id)));
        Assert.False(cache.Contains(CacheKeys.Product(product.Id)));
    }
}

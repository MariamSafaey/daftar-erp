using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Options;
using Erp.Application.DTOs.Sales;
using Erp.Application.Services;
using Erp.Domain.Entities;
using Erp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Erp.Infrastructure.Persistence.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Erp.UnitTests.Concurrency;

/// <summary>
/// Finding 02: the order number was the highest existing number plus one, read without a lock, so two
/// cashiers saving at the same moment both read the same number and the second insert died on the unique
/// index with a 500 - after the order had been typed in.
///
/// Provider note, stated plainly: SQLite has no sequences, so these tests exercise the generator's
/// non-sequence fallback. The SQL Server sequence itself is pinned in SqlServerModelTests, which reads the
/// DDL the migration emits. What is proven here is the property that matters and that the old code lacked:
/// parallel callers never receive the same number.
/// </summary>
public class OrderNumberConcurrencyTests
{
    private static OrderService Build(SqliteTestDb db, UnitOfWork uow, ICurrentUserService currentUser, TimeProvider clock) =>
        new(uow, new FakeBus(), new FakeCache(), new FakeApprovals(), currentUser,
            new Erp.Infrastructure.Persistence.OrderNumberGenerator(
                db.NewContext(), clock, NullLogger<Erp.Infrastructure.Persistence.OrderNumberGenerator>.Instance),
            new OrderAccessPolicy(uow, currentUser), new FakeOrderRealtime(),
            Options.Create(TestOptions.Approvals), clock, NullLogger<OrderService>.Instance);

    [Fact]
    public async Task TheGenerator_NeverIssuesTheSameNumberTwice()
    {
        using var db = new SqliteTestDb();
        var generator = new Erp.Infrastructure.Persistence.OrderNumberGenerator(
            db.NewContext(), new TestClock(), NullLogger<Erp.Infrastructure.Persistence.OrderNumberGenerator>.Instance);

        var numbers = await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => Task.Run(() => generator.NextAsync())));

        Assert.Equal(numbers.Length, numbers.Distinct().Count());
        Assert.All(numbers, n => Assert.Matches(@"^ORD-\d{6}-\d{5,}$", n));
    }

    [Fact]
    public async Task ParallelOrderCreation_KeepsEveryOrderAndGivesEachADistinctNumber()
    {
        using var db = new SqliteTestDb();
        var branch = await db.SeedBranchAsync();
        var (product, warehouse) = await db.SeedProductAsync(branch, stock: 500);
        var customer = await db.SeedCustomerAsync();

        var request = new CreateOrderRequest(
            customer.Id, branch.Id, warehouse.Id,
            new[] { new CreateOrderItemRequest(product.Id, 1, null) }, null, null, null);

        const int cashiers = 6;

        async Task<string> CreateAsync()
        {
            var (context, uow) = db.NewUnitOfWork();
            await using (context)
            {
                var service = Build(db, uow, new FakeCurrentUser(), new TestClock());
                var order = await service.CreateAsync(request);
                return order.OrderNumber;
            }
        }

        var numbers = await Task.WhenAll(Enumerable.Range(0, cashiers).Select(_ => Task.Run(CreateAsync)));

        Assert.Equal(cashiers, numbers.Distinct().Count());

        await using var verify = db.NewContext();
        Assert.Equal(cashiers, await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .CountAsync(verify.Orders));
    }

    /// <summary>
    /// The same race on the in-memory provider, where nothing hides it: no locking, no transactions and no
    /// unique index. "Read the highest number and add one" gives two cashiers the same number here, which
    /// is the defect itself; the generator cannot, because it never reads a row to decide.
    /// </summary>
    [Fact]
    public async Task ParallelOrderCreationOnTheInMemoryProvider_AlsoKeepsNumbersDistinct()
    {
        var root = new InMemoryDatabaseRoot();
        var name = $"erp-order-race-{Guid.NewGuid():N}";

        AppDbContext NewContext()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(name, root)
                .ConfigureWarnings(w => w.Ignore(
                    Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            return new AppDbContext(options, new FakeCurrentUser(), new TestClock());
        }

        Guid branchId, warehouseId, productId, customerId;
        await using (var seed = NewContext())
        {
            var branch = new Branch { Code = "CAI", Name = "Cairo Branch" };
            var warehouse = new Warehouse { Code = "CAI-W1", Name = "Cairo Warehouse", Branch = branch };
            var category = new Category { Name = "Cable" };
            var product = new Product
            {
                Sku = "SKU-1", Name = "Cable roll", Category = category,
                UnitPrice = 100m, CostPrice = 60m, ReorderLevel = 5
            };
            var customer = new Customer { Name = "Nile Trading Co." };
            seed.AddRange(branch, warehouse, category, product, customer);
            await seed.SaveChangesAsync();

            branchId = branch.Id;
            warehouseId = warehouse.Id;
            productId = product.Id;
            customerId = customer.Id;
        }

        var request = new CreateOrderRequest(
            customerId, branchId, warehouseId,
            new[] { new CreateOrderItemRequest(productId, 1, null) }, null, null, null);

        const int cashiers = 8;

        async Task<string> CreateAsync()
        {
            await using var context = NewContext();
            var uow = new UnitOfWork(context);
            var caller = new FakeCurrentUser();
            var service = new OrderService(uow, new FakeBus(), new FakeCache(), new FakeApprovals(),
                caller,
                new Erp.Infrastructure.Persistence.OrderNumberGenerator(
                    context, new TestClock(), NullLogger<Erp.Infrastructure.Persistence.OrderNumberGenerator>.Instance),
                new OrderAccessPolicy(uow, caller), new FakeOrderRealtime(),
                Options.Create(TestOptions.Approvals), new TestClock(), NullLogger<OrderService>.Instance);

            var order = await service.CreateAsync(request);
            return order.OrderNumber;
        }

        var numbers = await Task.WhenAll(Enumerable.Range(0, cashiers).Select(_ => Task.Run(CreateAsync)));

        Assert.Equal(cashiers, numbers.Distinct().Count());

        await using var verify = NewContext();
        Assert.Equal(cashiers, await verify.Orders.CountAsync());
    }
}

using Erp.Application.Common.Interfaces;
using Erp.Domain.Entities;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Persistence.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Erp.UnitTests;

/// <summary>
/// A real relational database for the concurrency tests.
///
/// The rest of the suite runs on the EF in-memory provider, which has no schema, no unique indexes and no
/// transactions: it cannot fail a duplicate order number and it cannot enforce an optimistic concurrency
/// token, which is exactly why the audit's concurrency defects were invisible here. SQLite is a real
/// engine - real DDL, real indexes, real BEGIN/COMMIT - so a second writer that lost a race is rejected by
/// the database rather than by a dictionary in the test.
///
/// It is not SQL Server, and this file says so plainly rather than pretending otherwise: `rowversion`
/// columns do not exist here, so the ApprovalRequest guard under test is the Status concurrency token and
/// the transaction, not the row version stamp. The SQL Server-specific half is pinned separately by
/// SqlServerModelTests, which reads the generated DDL.
/// </summary>
public sealed class SqliteTestDb : IDisposable
{
    private readonly string _path;

    public SqliteTestDb()
    {
        _path = Path.Combine(Path.GetTempPath(), $"erp-sqlite-{Guid.NewGuid():N}.db");
        ConnectionString = $"Data Source={_path};Pooling=False;Default Timeout=30";

        using var context = NewContext();
        context.Database.EnsureCreated();

        // WAL lets the concurrency tests have several readers and one writer without the whole database
        // serialising on a single lock. Without it the parallel-writer tests measure SQLite's locking, not
        // the application's.
        context.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
    }

    public string ConnectionString { get; }

    /// <summary>Creates a fresh, independent connection to the same database. Two of these are two writers.</summary>
    public AppDbContext NewContext(ICurrentUserService? currentUser = null, TimeProvider? clock = null) =>
        NewContext(null, currentUser, clock);

    public AppDbContext NewContext(
        Action<DbContextOptionsBuilder<AppDbContext>>? configure,
        ICurrentUserService? currentUser = null,
        TimeProvider? clock = null)
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(ConnectionString);
        configure?.Invoke(builder);

        return new AppDbContext(builder.Options, currentUser ?? new FakeCurrentUser(), clock ?? new TestClock());
    }

    public (AppDbContext Context, UnitOfWork Uow) NewUnitOfWork(ICurrentUserService? currentUser = null, TimeProvider? clock = null)
    {
        var context = NewContext(currentUser, clock);
        return (context, new UnitOfWork(context));
    }

    public async Task<Branch> SeedBranchAsync()
    {
        await using var context = NewContext();
        var branch = new Branch { Code = "CAI", Name = "Cairo Branch" };
        var warehouse = new Warehouse { Code = "CAI-W1", Name = "Cairo Warehouse", Branch = branch };
        context.Branches.Add(branch);
        context.Warehouses.Add(warehouse);
        await context.SaveChangesAsync();
        return branch;
    }

    public async Task<(Product Product, Warehouse Warehouse)> SeedProductAsync(Branch branch, int stock = 100)
    {
        await using var context = NewContext();
        var category = new Category { Name = "Cable" };
        var product = new Product
        {
            Sku = "SKU-1", Name = "Cable roll", Category = category,
            UnitPrice = 100m, CostPrice = 60m, ReorderLevel = 5
        };
        var warehouse = await context.Warehouses.FirstAsync(w => w.BranchId == branch.Id);

        context.Categories.Add(category);
        context.Products.Add(product);
        context.StockItems.Add(new StockItem { Product = product, Warehouse = warehouse, Quantity = stock });
        await context.SaveChangesAsync();
        return (product, warehouse);
    }

    /// <summary>Approval requests carry required user relations, so the requester and reviewers must be rows.</summary>
    public async Task<User> SeedUserAsync(string fullName)
    {
        await using var context = NewContext();
        var user = new User
        {
            Email = $"user-{Guid.NewGuid():N}@erp.local",
            FullName = fullName,
            PasswordHash = "not-a-real-hash",
            IsActive = true
        };
        context.Users.Add(user);
        await context.SaveChangesAsync();
        return user;
    }

    public async Task<Customer> SeedCustomerAsync()
    {
        await using var context = NewContext();
        var customer = new Customer { Name = "Nile Trading Co." };
        context.Customers.Add(customer);
        await context.SaveChangesAsync();
        return customer;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (IOException)
        {
            // A leaked handle on Windows keeps the file; the temp directory is not ours to clean.
        }
    }
}

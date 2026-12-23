using Erp.Application.Common.Interfaces;
using Erp.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Erp.Infrastructure.Persistence;

/// <summary>Two branches, three warehouses, a small catalogue and stock, so the API has something to show.</summary>
public static class DemoDataSeeder
{
    public static async Task SeedAsync(AppDbContext db, ILogger logger, CancellationToken ct = default)
        => await SeedAsync(db, logger, createDemoAccounts: false, passwordHasher: null, ct);

    /// <summary>
    /// <paramref name="createDemoAccounts"/> is on only in Development: it creates the handful of demo staff
    /// accounts the demo history needs (a salesperson, a branch manager, a warehouse keeper and the read-only
    /// demo account), linked to the seeded employees so their branch comes from the employee record exactly as
    /// it does for a real account. It never touches an account that already exists, so a deployment's own
    /// accounts and passwords are left alone.
    /// </summary>
    public static async Task SeedAsync(
        AppDbContext db, ILogger logger, bool createDemoAccounts, IPasswordHasher? passwordHasher,
        CancellationToken ct = default)
    {
        if (await db.Branches.AnyAsync(ct)) return;

        // The coordinates are the city centres of Cairo and Alexandria, not surveyed shopfronts: they are
        // seeded so the map has something real to draw, and a person with the actual address replaces them.
        var cairo = new Branch
        {
            Code = "CAI", Name = "Cairo Branch", Address = "12 El Nasr Street, Cairo", Phone = "+20 2 1234 5678",
            WorkingHours = "Sat-Thu 09:00-18:00", ManagerName = "Omar Fathy",
            Latitude = 30.0444, Longitude = 31.2357
        };
        var alex = new Branch
        {
            Code = "ALX", Name = "Alexandria Branch", Address = "44 Corniche Road, Alexandria", Phone = "+20 3 8765 4321",
            WorkingHours = "Sat-Thu 09:00-18:00",
            Latitude = 31.2001, Longitude = 29.9187
        };

        var cairoMain = new Warehouse { Code = "CAI-W1", Name = "Cairo Main Warehouse", Branch = cairo };
        var cairoOverflow = new Warehouse { Code = "CAI-W2", Name = "Cairo Overflow Store", Branch = cairo };
        var alexWarehouse = new Warehouse { Code = "ALX-W1", Name = "Alexandria Warehouse", Branch = alex };

        var stationery = new Category { Name = "Stationery" };
        var electronics = new Category { Name = "Electronics" };
        var office = new Category { Name = "Office Furniture" };
        var paper = new Category { Name = "Paper", Parent = stationery };

        var products = new List<Product>
        {
            new() { Sku = "STA-1001", Name = "A4 Copy Paper (500 sheets)", Category = paper, UnitPrice = 95m, CostPrice = 62m, ReorderLevel = 40 },
            new() { Sku = "STA-1002", Name = "Gel Pen, Black (box of 12)", Category = stationery, UnitPrice = 120m, CostPrice = 78m, ReorderLevel = 25 },
            new() { Sku = "STA-1003", Name = "Sticky Notes, 76x76mm", Category = stationery, UnitPrice = 45m, CostPrice = 24m, ReorderLevel = 30 },
            new() { Sku = "ELE-2001", Name = "27-inch 4K Monitor", Category = electronics, UnitPrice = 12500m, CostPrice = 9800m, ReorderLevel = 5 },
            new() { Sku = "ELE-2002", Name = "USB-C Docking Station", Category = electronics, UnitPrice = 3400m, CostPrice = 2450m, ReorderLevel = 8 },
            new() { Sku = "ELE-2003", Name = "Wireless Keyboard", Category = electronics, UnitPrice = 1450m, CostPrice = 990m, ReorderLevel = 10 },
            new() { Sku = "OFF-3001", Name = "Ergonomic Office Chair", Category = office, UnitPrice = 7800m, CostPrice = 5200m, ReorderLevel = 4 },
            new() { Sku = "OFF-3002", Name = "Standing Desk, 140cm", Category = office, UnitPrice = 11200m, CostPrice = 8100m, ReorderLevel = 3 }
        };

        db.Branches.AddRange(cairo, alex);
        db.Warehouses.AddRange(cairoMain, cairoOverflow, alexWarehouse);
        db.Categories.AddRange(stationery, electronics, office, paper);
        db.Products.AddRange(products);

        foreach (var product in products)
        {
            db.StockItems.Add(new StockItem { Product = product, Warehouse = cairoMain, Quantity = product.ReorderLevel * 3 + 12 });
            db.StockItems.Add(new StockItem { Product = product, Warehouse = alexWarehouse, Quantity = product.ReorderLevel + 6 });
        }

        db.Customers.AddRange(
            new Customer { Name = "Nile Trading Co.", Email = "purchasing@niletrading.example", Phone = "+20 100 111 2233", Address = "Heliopolis, Cairo" },
            new Customer { Name = "Delta Schools Group", Email = "admin@deltaschools.example", Phone = "+20 100 444 5566", Address = "Mansoura" },
            new Customer { Name = "Sara Hassan", Email = "sara.hassan@example.com", Phone = "+20 101 777 8899", Address = "Zamalek, Cairo" });

        db.Employees.AddRange(
            new Employee { EmployeeNumber = "EMP-001", FullName = "Omar Fathy", Branch = cairo, Position = "Branch Manager", HireDate = new DateTime(2023, 3, 1, 0, 0, 0, DateTimeKind.Utc), Salary = 24000m },
            new Employee { EmployeeNumber = "EMP-002", FullName = "Mona Adel", Branch = cairo, Position = "Warehouse Keeper", HireDate = new DateTime(2024, 1, 15, 0, 0, 0, DateTimeKind.Utc), Salary = 12500m },
            new Employee { EmployeeNumber = "EMP-003", FullName = "Khaled Samir", Branch = alex, Position = "Sales Agent", HireDate = new DateTime(2024, 8, 5, 0, 0, 0, DateTimeKind.Utc), Salary = 14000m });

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Seeded demo data: {Branches} branches, {Products} products", 2, products.Count);

        if (createDemoAccounts && passwordHasher is not null)
            await SeedDemoAccountsAsync(db, logger, passwordHasher, ct);
    }

    /// <summary>The demo staff, created once, with the development password the seeder already publishes.</summary>
    private static async Task SeedDemoAccountsAsync(
        AppDbContext db, ILogger logger, IPasswordHasher hasher, CancellationToken ct)
    {
        const string password = "ChangeMe-Development-Only-1";

        var roles = await db.Roles.ToDictionaryAsync(r => r.Name, StringComparer.OrdinalIgnoreCase, ct);
        if (roles.Count == 0) return;

        var employees = await db.Employees.ToListAsync(ct);
        var created = new List<string>();

        async Task AddAsync(string email, string fullName, string roleName, string? employeeNumber)
        {
            if (await db.Users.AnyAsync(u => u.Email == email, ct)) return;
            if (!roles.TryGetValue(roleName, out var role)) return;

            var user = new User
            {
                Email = email,
                FullName = fullName,
                PasswordHash = hasher.Hash(password),
                IsActive = true
            };
            user.UserRoles.Add(new UserRole { User = user, RoleId = role.Id, Role = role });
            db.Users.Add(user);

            var employee = employeeNumber is null
                ? null
                : employees.FirstOrDefault(e => e.EmployeeNumber == employeeNumber && e.UserId is null);
            if (employee is not null) employee.UserId = user.Id;

            created.Add(email);
        }

        // The employee records already exist with their branch, so the branch scope works from the first order.
        await AddAsync("omar.fathy@erp.local", "Omar Fathy", "BranchManager", "EMP-001");
        await AddAsync("mona.adel@erp.local", "Mona Adel", "WarehouseKeeper", "EMP-002");
        await AddAsync("khaled.samir@erp.local", "Khaled Samir", "SalesAgent", "EMP-003");
        await AddAsync("demo@erp.local", "Demo User", "Auditor", null);

        if (created.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Seeded {Count} demo accounts for local development: {Emails}",
                created.Count, string.Join(", ", created));
        }
    }
}

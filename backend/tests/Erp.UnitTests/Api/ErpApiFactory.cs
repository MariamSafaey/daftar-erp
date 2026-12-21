using Erp.Application.Common.Interfaces;
using Erp.Domain.Entities;
using Erp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.UnitTests.Api;

/// <summary>
/// Hosts the real API pipeline (routing, JWT, permission policies, rate limiter, exception middleware)
/// over the in-memory provider, so the endpoint layer is exercised without a database.
/// </summary>
public sealed class ErpApiFactory : WebApplicationFactory<Program>
{
    public const string AdminEmail = "admin@erp.local";
    public const string AdminPassword = "ChangeMe-Development-Only-1";

    private readonly string _database = $"erp-http-{Guid.NewGuid():N}";
    private readonly object _gate = new();
    private bool _seeded;

    public static readonly (string Email, string Password, string Role)[] Users =
    {
        ("keeper@erp.local", "Keeper123!", "WarehouseKeeper"),
        ("sales@erp.local", "Sales123!", "SalesAgent"),
        // A second salesperson, so "someone else's order" is a real second account and not the same user
        // with a different token.
        ("sales2@erp.local", "Sales234!", "SalesAgent"),
        ("accountant@erp.local", "Account123!", "Accountant"),
        ("auditor@erp.local", "Auditor123!", "Auditor"),
        ("manager@erp.local", "Manager123!", "BranchManager"),
        ("gm@erp.local", "General123!", "GeneralManager")
    };

    /// <summary>The branch the manager account runs, so a branch-scoped order can be proven over HTTP.</summary>
    public Guid ManagerBranchId { get; private set; }

    /// <summary>
    /// Program reads the rate-limit section while registering services, before the host is built, so
    /// configuration added later in ConfigureWebHost would arrive too late. Environment variables are
    /// part of the builder's configuration from the start, which is early enough.
    /// </summary>
    /// <summary>
    /// The shipped appsettings.json carries neither a signing key nor an administrator password: the API
    /// refuses the published placeholder by name and the seeder refuses an empty password, which is what a
    /// deployment wants. The test host is Development and needs both, so it supplies them here.
    /// </summary>
    private const string TestSigningKey = "unit-test-signing-key-0123456789-abcdefghijklmnop";

    static ErpApiFactory()
    {
        Environment.SetEnvironmentVariable("Jwt__SigningKey", TestSigningKey);
        Environment.SetEnvironmentVariable("Seed__AdminPassword", AdminPassword);
        Environment.SetEnvironmentVariable("RateLimiting__GlobalPermitLimitPerMinute", "100000");
        Environment.SetEnvironmentVariable("RateLimiting__WritePermitLimitPerMinute", "100000");
        Environment.SetEnvironmentVariable("RateLimiting__AuthPermitLimitPerFiveMinutes", "100000");
        Environment.SetEnvironmentVariable("Hangfire__Enabled", "false");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:Provider"] = "InMemory",
            ["Database:InMemoryName"] = _database,
            ["Redis:Enabled"] = "false",
            ["RabbitMq:Enabled"] = "false",
            ["Hangfire:Enabled"] = "false",
            ["Seed:Enabled"] = "true",
            ["Seed:DemoData"] = "true",
            ["RateLimiting:GlobalPermitLimitPerMinute"] = "100000",
            ["RateLimiting:WritePermitLimitPerMinute"] = "100000",
            ["RateLimiting:AuthPermitLimitPerFiveMinutes"] = "100000"
        }));
    }

    /// <summary>One user per seeded role, so the permission matrix can be exercised over HTTP.</summary>
    public void EnsureSeeded()
    {
        lock (_gate)
        {
            if (_seeded) return;

            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();

            foreach (var (email, password, roleName) in Users)
            {
                if (db.Users.Any(u => u.Email == email)) continue;

                var role = db.Roles.First(r => r.Name == roleName);
                var user = new User
                {
                    Email = email,
                    FullName = $"{roleName} Test User",
                    PasswordHash = hasher.Hash(password),
                    IsActive = true
                };
                user.UserRoles.Add(new UserRole { User = user, RoleId = role.Id, Role = role });
                db.Users.Add(user);
            }

            db.SaveChanges();

            // The manager runs the first seeded branch, which is what makes "their branch" mean something in
            // the permission tests. Without an employee record a manager has no branch at all.
            var manager = db.Users.First(u => u.Email == "manager@erp.local");
            var branch = db.Branches.OrderBy(b => b.Code).First();
            ManagerBranchId = branch.Id;

            if (!db.Employees.Any(e => e.UserId == manager.Id))
            {
                db.Employees.Add(new Employee
                {
                    EmployeeNumber = "EMP-MGR",
                    FullName = "Branch Manager Test User",
                    BranchId = branch.Id,
                    UserId = manager.Id,
                    Position = "Branch Manager",
                    HireDate = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                    Salary = 20000m
                });
                db.SaveChanges();
            }

            _seeded = true;
        }
    }
}

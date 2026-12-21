using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Options;
using Erp.Domain.Entities;
using Erp.Infrastructure.Identity;
using Erp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Erp.UnitTests.Infrastructure;

/// <summary>
/// The seeded defaults the company confirmed, read back from a database the real initializer built:
/// salesperson 5% and 5,000, branch manager 15% and 50,000, general manager unlimited, each on its own rung.
/// The numbers live on the role record, so this is where they are checked.
/// </summary>
public class SeededCeilingTests
{
    private sealed class NoUser : ICurrentUserService
    {
        public Guid? UserId => null;
        public string? Email => null;
        public bool IsAuthenticated => false;
        public string? IpAddress => null;
        public string? TraceId => null;
        public IReadOnlyCollection<string> Roles => Array.Empty<string>();
        public IReadOnlyCollection<string> Permissions => Array.Empty<string>();
        public bool HasPermission(string permission) => false;
    }

    private static ServiceProvider Services(string database) =>
        new ServiceCollection()
            .AddLogging()
            .AddOptions()
            .AddSingleton<ICurrentUserService, NoUser>()
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IPasswordHasher, PasswordHasher>()
            .Configure<SeedOptions>(options =>
            {
                options.Enabled = true;
                options.DemoData = false;
                options.AdminPassword = "ChangeMe-Development-Only-1";
            })
            .AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(database))
            .BuildServiceProvider();

    [Fact]
    public async Task TheSeededRolesCarryTheConfirmedCeilingsAndRungs()
    {
        var database = $"erp-seed-{Guid.NewGuid():N}";
        await using var provider = Services(database);

        await DbInitializer.InitializeAsync(provider);

        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var sales = await db.Roles.SingleAsync(r => r.Name == "SalesAgent");
        Assert.Equal(5m, sales.MaxDiscountPercent);
        Assert.Equal(5000m, sales.MaxOrderTotal);

        var branch = await db.Roles.SingleAsync(r => r.Name == "BranchManager");
        Assert.Equal(15m, branch.MaxDiscountPercent);
        Assert.Equal(50000m, branch.MaxOrderTotal);

        var general = await db.Roles.SingleAsync(r => r.Name == "GeneralManager");
        Assert.Null(general.MaxDiscountPercent);
        Assert.Null(general.MaxOrderTotal);

        Assert.True(branch.ApprovalLevel > sales.ApprovalLevel);
        Assert.True(general.ApprovalLevel > branch.ApprovalLevel);
        Assert.True(sales.ApprovalLevel > 0);

        // The general manager can decide; the salesperson can only raise.
        var decide = await db.Roles
            .Where(r => r.RolePermissions.Any(rp => rp.Permission!.Code == "approvals.decide"))
            .Select(r => r.Name)
            .ToListAsync();

        Assert.Contains("GeneralManager", decide);
        Assert.Contains("BranchManager", decide);
        Assert.DoesNotContain("SalesAgent", decide);
    }

    [Fact]
    public async Task SeedingAgain_DoesNotOverwriteACeilingSomebodyEdited()
    {
        var database = $"erp-seed-{Guid.NewGuid():N}";
        await using var provider = Services(database);
        await DbInitializer.InitializeAsync(provider);

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var sales = await db.Roles.SingleAsync(r => r.Name == "SalesAgent");
            sales.SetCeiling(9m, 9000m, sales.ApprovalLevel);
            await db.SaveChangesAsync();
        }

        // A restart runs the initializer again. It writes defaults for roles it creates, never an override.
        await DbInitializer.InitializeAsync(provider);

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var sales = await db.Roles.SingleAsync(r => r.Name == "SalesAgent");

            Assert.Equal(9m, sales.MaxDiscountPercent);
            Assert.Equal(9000m, sales.MaxOrderTotal);
        }
    }
}

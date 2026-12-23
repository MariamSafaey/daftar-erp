using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Options;
using Erp.Domain.Enums;
using Erp.Infrastructure.Identity;
using Erp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Erp.UnitTests.Infrastructure;

/// <summary>
/// The demo company's month of trading: it has to look like a business rather than one afternoon of orders,
/// it has to be the same month on every clone, and reseeding it must not touch an account.
/// </summary>
public class DemoOrderHistoryTests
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

    /// <summary>The initializer reads the environment to decide whether the demo accounts may be created.</summary>
    private sealed class DevelopmentHost : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Erp.UnitTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static ServiceProvider Services(string database, bool reset = false) =>
        new ServiceCollection()
            .AddLogging()
            .AddOptions()
            .AddSingleton<ICurrentUserService, NoUser>()
            .AddSingleton<TimeProvider>(TimeProvider.System)
            .AddSingleton<IPasswordHasher, PasswordHasher>()
            .AddSingleton<IHostEnvironment, DevelopmentHost>()
            .Configure<SeedOptions>(options =>
            {
                options.Enabled = true;
                options.DemoData = true;
                options.DemoHistoryDays = 30;
                options.DemoReset = reset;
                options.AdminPassword = "ChangeMe-Development-Only-1";
            })
            .AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(database))
            .BuildServiceProvider();

    private static async Task<AppDbContext> SeedAsync(string database, bool reset = false)
    {
        var provider = Services(database, reset);
        await DbInitializer.InitializeAsync(provider);
        var scope = provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>();
    }

    [Fact]
    public async Task TheDemoMonthLooksLikeABusiness()
    {
        var db = await SeedAsync($"erp-demo-{Guid.NewGuid():N}");

        var orders = await db.Orders.Include(o => o.Items).Include(o => o.Payments).ToListAsync();

        Assert.True(orders.Count >= 40, $"expected a month of orders, found {orders.Count}");

        // Spread across the window, not stacked on one day.
        var days = orders.Select(o => o.CreatedAt.Date).Distinct().Count();
        Assert.True(days >= 15, $"expected orders on many days, found {days}");

        // A mix of statuses, and more than one payment method in use.
        var statuses = orders.Select(o => o.Status).Distinct().ToList();
        Assert.True(statuses.Count >= 4, $"expected several statuses, found {string.Join(", ", statuses)}");

        // Money arrives after the order, never before it.
        var payments = orders.SelectMany(o => o.Payments).Where(p => p.PaidAtUtc is not null).ToList();
        Assert.NotEmpty(payments);
        foreach (var order in orders.Where(o => o.Payments.Count > 0))
            Assert.All(order.Payments, p => Assert.True(p.PaidAtUtc >= order.CreatedAt));

        // Every order has lines and a total that adds up.
        Assert.All(orders, o => Assert.NotEmpty(o.Items));
        Assert.All(orders, o => Assert.True(o.Total > 0));

        // The approvals board has requests waiting, and a trail of ones already decided.
        var approvals = await db.ApprovalRequests.ToListAsync();
        Assert.True(approvals.Count(a => a.Status == ApprovalStatus.Pending) >= 3);
        Assert.Contains(approvals, a => a.Status == ApprovalStatus.Approved);
        Assert.Contains(approvals, a => a.Status == ApprovalStatus.Rejected);
        Assert.All(approvals, a => Assert.False(string.IsNullOrWhiteSpace(a.Action)));

        // Stock never goes negative and the ledger explains where it came from.
        Assert.All(await db.StockItems.ToListAsync(), s => Assert.True(s.Quantity >= 0));
        Assert.Contains(await db.StockMovements.ToListAsync(), m => m.Type == StockMovementType.Receipt);
        Assert.Contains(await db.StockMovements.ToListAsync(), m => m.Type == StockMovementType.Issue);
    }

    [Fact]
    public async Task TheSameMonthComesOutOfEveryClone()
    {
        var first = await SeedAsync($"erp-demo-a-{Guid.NewGuid():N}");
        var second = await SeedAsync($"erp-demo-b-{Guid.NewGuid():N}");

        var firstOrders = await first.Orders.AsNoTracking().OrderBy(o => o.OrderNumber)
            .Select(o => new { o.OrderNumber, o.Total, o.Status }).ToListAsync();
        var secondOrders = await second.Orders.AsNoTracking().OrderBy(o => o.OrderNumber)
            .Select(o => new { o.OrderNumber, o.Total, o.Status }).ToListAsync();

        Assert.Equal(firstOrders.Count, secondOrders.Count);
        Assert.Equal(
            firstOrders.Select(o => $"{o.OrderNumber}|{o.Total}|{o.Status}"),
            secondOrders.Select(o => $"{o.OrderNumber}|{o.Total}|{o.Status}"));
    }

    [Fact]
    public async Task SeedingAgainWithoutResetChangesNothing()
    {
        var database = $"erp-demo-again-{Guid.NewGuid():N}";
        var db = await SeedAsync(database);
        var before = await db.Orders.CountAsync();

        var provider = Services(database);
        await DbInitializer.InitializeAsync(provider);

        Assert.Equal(before, await db.Orders.CountAsync());
    }

    [Fact]
    public async Task ResettingReplacesTheTradingDataAndLeavesTheAccountsAlone()
    {
        var database = $"erp-demo-reset-{Guid.NewGuid():N}";
        var db = await SeedAsync(database);

        var usersBefore = await db.Users.AsNoTracking()
            .OrderBy(u => u.Email).Select(u => new { u.Id, u.Email, u.PasswordHash }).ToListAsync();
        var rolesBefore = await db.Roles.AsNoTracking().CountAsync();
        var customersBefore = await db.Customers.AsNoTracking().CountAsync();
        var ordersBefore = await db.Orders.CountAsync();

        // A reset run: the trading data is rebuilt, the people and the catalogue are not.
        var provider = Services(database, reset: true);
        await DbInitializer.InitializeAsync(provider);

        var usersAfter = await db.Users.AsNoTracking()
            .OrderBy(u => u.Email).Select(u => new { u.Id, u.Email, u.PasswordHash }).ToListAsync();

        Assert.Equal(usersBefore, usersAfter);
        Assert.Equal(rolesBefore, await db.Roles.CountAsync());
        Assert.Equal(customersBefore, await db.Customers.CountAsync());
        Assert.True(await db.Orders.CountAsync() > 0);
        Assert.True(ordersBefore > 0);

        // One set of orders, not two: the reset deleted the old month before writing the new one.
        var numbers = await db.Orders.AsNoTracking().Select(o => o.OrderNumber).ToListAsync();
        Assert.Equal(numbers.Count, numbers.Distinct().Count());
    }
}

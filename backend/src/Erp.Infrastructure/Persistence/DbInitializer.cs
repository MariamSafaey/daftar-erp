using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Options;
using Erp.Application.Common.Security;
using Erp.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Infrastructure.Persistence;

/// <summary>Applies migrations (or creates the in-memory store) and seeds permissions, the seven roles, the admin account and demo data.</summary>
public static class DbInitializer
{
    public static async Task InitializeAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("DbInitializer");
        var db = provider.GetRequiredService<AppDbContext>();
        var seed = provider.GetRequiredService<IOptions<SeedOptions>>().Value;

        // Relational databases are brought up by migrations, so schema changes are versioned and
        // reviewable instead of being inferred from the current model. The in-memory provider used in
        // development and tests has no migration support, so it still builds its store from the model.
        if (db.Database.IsRelational())
        {
            await db.Database.MigrateAsync(ct);
            logger.LogInformation("Database migrations applied");
        }
        else
        {
            await db.Database.EnsureCreatedAsync(ct);
        }

        if (!seed.Enabled)
        {
            logger.LogInformation("Seeding disabled by configuration");
            return;
        }

        await SeedIdentityAsync(provider, db, seed, logger, ct);

        if (seed.DemoData)
        {
            var environment = provider.GetService<IHostEnvironment>();
            var development = environment?.IsDevelopment() ?? false;

            await DemoDataSeeder.SeedAsync(db, logger,
                createDemoAccounts: development,
                passwordHasher: provider.GetRequiredService<IPasswordHasher>(), ct);

            // The demo company's month of trading: orders, payments, stock movements and the approvals they
            // leave behind. Deterministic, so every clone shows the same business, and skipped entirely once
            // orders exist unless Seed:DemoReset asks for a replacement. A failure here must not stop the API
            // from starting: the demo is worth having, the application is not optional.
            try
            {
                await DemoOrderHistorySeeder.SeedAsync(db, seed, logger, ct);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Seeding the demo order history failed; the API will start without it");
            }
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Database ready");
    }

    private static async Task SeedIdentityAsync(
        IServiceProvider provider, AppDbContext db, SeedOptions seed, ILogger logger, CancellationToken ct)
    {
        var existingCodes = await db.Permissions.Select(p => p.Code).ToListAsync(ct);
        foreach (var (code, group, description) in Permissions.All)
        {
            if (existingCodes.Contains(code)) continue;
            db.Permissions.Add(new Permission { Code = code, Group = group, Description = description });
        }

        await db.SaveChangesAsync(ct);

        var permissions = await db.Permissions.ToListAsync(ct);
        string[] All() => permissions.Select(p => p.Code).ToArray();

        var rolePermissions = new Dictionary<string, string[]>
        {
            [RoleNames.SuperAdmin] = All(),
            [RoleNames.Admin] = All(),
            // A branch manager now opens the ceilings screen: roles.read is what its ladder and the role list
            // behind it require. Read only - changing a ceiling needs roles.write, which stays with the
            // administrators, and approving is still bounded by the ladder the manager sits on.
            [RoleNames.BranchManager] = new[]
            {
                Permissions.Branches.Read, Permissions.Warehouses.Read, Permissions.Employees.Read,
                Permissions.Employees.Write, Permissions.Products.Read, Permissions.Stock.Read,
                Permissions.Stock.Adjust, Permissions.Orders.Read, Permissions.Orders.Write,
                Permissions.Payments.Read, Permissions.Approvals.Read, Permissions.Approvals.Decide,
                Permissions.Reports.Read, Permissions.Roles.Read
            },
            // The general manager sits above the branch managers and decides what no branch manager can.
            // The general manager sits on the ladder too, so it reads the same ladder the branch managers do.
            [RoleNames.GeneralManager] = new[]
            {
                Permissions.Branches.Read, Permissions.Warehouses.Read, Permissions.Employees.Read,
                Permissions.Employees.Write, Permissions.Products.Read, Permissions.Stock.Read,
                Permissions.Stock.Adjust, Permissions.Orders.Read, Permissions.Orders.Write,
                Permissions.Payments.Read, Permissions.Approvals.Read, Permissions.Approvals.Decide,
                Permissions.Reports.Read, Permissions.Roles.Read
            },
            // A warehouse keeper fulfils orders and moves stock between warehouses, so it needs the branch
            // context those screens show. It still cannot see customers' payments, reports or the audit trail.
            [RoleNames.WarehouseKeeper] = new[]
            {
                Permissions.Branches.Read, Permissions.Warehouses.Read, Permissions.Products.Read,
                Permissions.Stock.Read, Permissions.Stock.Adjust, Permissions.Orders.Read
            },
            // A salesperson raises orders, so its new-order screen needs the branch and warehouse it sells
            // from and the customer it sells to (customers are gated by orders.read). Reads only: it cannot
            // create or edit a branch or a warehouse.
            [RoleNames.SalesAgent] = new[]
            {
                Permissions.Branches.Read, Permissions.Warehouses.Read,
                Permissions.Products.Read, Permissions.Stock.Read, Permissions.Orders.Read,
                Permissions.Orders.Write, Permissions.Payments.Read, Permissions.Payments.Write
            },
            // The accountant's report screen filters by branch, so it needs the branch list to fill the
            // filter. Read only, and nothing about stock, orders or users.
            [RoleNames.Accountant] = new[]
            {
                Permissions.Branches.Read, Permissions.Orders.Read, Permissions.Payments.Read,
                Permissions.Payments.Write, Permissions.Reports.Read, Permissions.Audit.Read
            },
            [RoleNames.Auditor] = new[]
            {
                Permissions.Users.Read, Permissions.Roles.Read, Permissions.Branches.Read,
                Permissions.Warehouses.Read, Permissions.Employees.Read, Permissions.Products.Read,
                Permissions.Stock.Read, Permissions.Orders.Read, Permissions.Payments.Read,
                Permissions.Approvals.Read, Permissions.Audit.Read, Permissions.Reports.Read
            }
        };

        var existingRoles = await db.Roles.Include(r => r.RolePermissions).ToListAsync(ct);

        foreach (var (roleName, codes) in rolePermissions)
        {
            var role = existingRoles.FirstOrDefault(r => r.Name == roleName);
            if (role is null)
            {
                role = new Role { Name = roleName, IsSystemRole = true, Description = $"{roleName} (seeded)" };

                // A role is created with the company's confirmed ceiling. A role that already exists is left
                // exactly as the roles screen last saved it: the seed writes defaults, never an override.
                if (SeededCeilings.TryGetValue(roleName, out var seeded))
                    role.SetCeiling(seeded.MaxDiscountPercent, seeded.MaxOrderTotal, seeded.Level);

                db.Roles.Add(role);
                existingRoles.Add(role);
            }

            var wanted = permissions.Where(p => codes.Contains(p.Code, StringComparer.OrdinalIgnoreCase)).ToList();
            var currentIds = role.RolePermissions.Select(rp => rp.PermissionId).ToHashSet();

            foreach (var permission in wanted.Where(p => !currentIds.Contains(p.Id)))
                role.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = permission.Id, Permission = permission });
        }

        await db.SaveChangesAsync(ct);

        await SeedFirstAdministratorAsync(provider, db, seed, existingRoles, logger, ct);
    }

    /// <summary>
    /// The ceilings the company confirmed, used only when a role is first created. They are data on the role
    /// record, not a rule in the code: the roles screen can change any of them and nothing here runs again
    /// for a role that already exists. The levels are what make escalation work; the names are only what the
    /// seed calls them.
    /// </summary>
    private static readonly Dictionary<string, (int Level, decimal? MaxDiscountPercent, decimal? MaxOrderTotal)> SeededCeilings = new()
    {
        [RoleNames.SalesAgent] = (10, 5m, 5000m),
        [RoleNames.BranchManager] = (20, 15m, 50000m),
        [RoleNames.GeneralManager] = (30, null, null),
        [RoleNames.Admin] = (40, null, null),
        [RoleNames.SuperAdmin] = (50, null, null)
    };

    /// <summary>The password shipped in configuration. It is public knowledge and must never protect a real account.</summary>
    private const string WellKnownDevelopmentPassword = "ChangeMe-Development-Only-1";

    /// <summary>The placeholder published in appsettings.json and the README; never a real password.</summary>
    private const string ShippedPlaceholderPassword = "REPLACE_WITH_A_STRONG_ADMIN_PASSWORD";

    /// <summary>
    /// The one-time bootstrap path for the first administrator.
    ///
    /// It runs only when the database holds no users at all, so it cannot recreate a deleted admin or
    /// quietly reset a password. The password must come from configuration (an environment variable or a
    /// secret), and outside Development the shipped default is refused outright rather than seeding an
    /// account whose password is printed in this repository. Registration over HTTP is not an alternative:
    /// that endpoint now requires an authenticated user holding users.write, which is exactly the account
    /// this step creates. Documented in the README under "First administrator".
    /// </summary>
    private static async Task SeedFirstAdministratorAsync(
        IServiceProvider provider, AppDbContext db, SeedOptions seed, List<Role> existingRoles, ILogger logger,
        CancellationToken ct)
    {
        if (await db.Users.AnyAsync(ct))
        {
            logger.LogDebug("Users already exist; the first-administrator bootstrap step does not run");
            return;
        }

        var environment = provider.GetService<IHostEnvironment>();
        var isDevelopment = environment?.IsDevelopment() ?? false;

        if (string.IsNullOrWhiteSpace(seed.AdminPassword))
        {
            logger.LogWarning(
                "No administrator exists and Seed:AdminPassword is empty, so none was created. "
                + "Set Seed__AdminPassword once, start the API to create the first administrator, then unset it.");
            return;
        }

        if (!isDevelopment && seed.AdminPassword == WellKnownDevelopmentPassword)
        {
            logger.LogError(
                "Refusing to create the first administrator with the development password outside Development. "
                + "Set Seed__AdminPassword to a real secret for this one-time step.");
            return;
        }

        // The placeholder that ships in appsettings.json is printed in the public repository, so it is refused
        // in every environment, not only outside Development: a fresh clone must not come up with an
        // administrator whose password is on the internet.
        if (seed.AdminPassword == ShippedPlaceholderPassword)
        {
            logger.LogError(
                "Refusing to create the first administrator with the placeholder password that ships in the "
                + "repository. Set Seed__AdminPassword to a real secret for this one-time step.");
            return;
        }

        var adminEmail = seed.AdminEmail.Trim().ToLowerInvariant();
        var hasher = provider.GetRequiredService<IPasswordHasher>();
        var superAdmin = existingRoles.First(r => r.Name == RoleNames.SuperAdmin);

        var admin = new User
        {
            Email = adminEmail,
            FullName = seed.AdminFullName,
            PasswordHash = hasher.Hash(seed.AdminPassword),
            IsActive = true
        };
        admin.UserRoles.Add(new UserRole { UserId = admin.Id, RoleId = superAdmin.Id });

        db.Users.Add(admin);
        await db.SaveChangesAsync(ct);

        logger.LogWarning(
            "Created the first administrator {Email} from configuration. Change its password, then remove "
            + "Seed__AdminPassword from the environment: this step never runs again while any user exists.", adminEmail);
    }
}

using System.Text.Json;
using Erp.Application.Common.Interfaces;
using Erp.Domain.Common;
using Erp.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Erp.Infrastructure.Persistence;

public class AppDbContext : DbContext
{
    // Which entities are audited and which fields never reach an audit row lives in the domain, next to the
    // entities, because the field catalogue the interface translates from reads the same list.

    private readonly ICurrentUserService _currentUser;
    private readonly TimeProvider _clock;

    public AppDbContext(DbContextOptions<AppDbContext> options, ICurrentUserService currentUser, TimeProvider clock)
        : base(options)
    {
        _currentUser = currentUser;
        _clock = clock;
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<StockItem> StockItems => Set<StockItem>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<ApprovalRequest> ApprovalRequests => Set<ApprovalRequest>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        ApplySoftDeleteFilters(modelBuilder);
        ApplySqlServerOnlyRules(modelBuilder);
        base.OnModelCreating(modelBuilder);
    }

    /// <summary>Every entity that inherits BaseEntity is filtered on IsDeleted; no query has to remember it.</summary>
    private static void ApplySoftDeleteFilters(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (!typeof(BaseEntity).IsAssignableFrom(entityType.ClrType)) continue;

            var parameter = System.Linq.Expressions.Expression.Parameter(entityType.ClrType, "e");
            var body = System.Linq.Expressions.Expression.Equal(
                System.Linq.Expressions.Expression.Property(parameter, nameof(BaseEntity.IsDeleted)),
                System.Linq.Expressions.Expression.Constant(false));

            modelBuilder.Entity(entityType.ClrType)
                .HasQueryFilter(System.Linq.Expressions.Expression.Lambda(body, parameter));
        }
    }

    /// <summary>
    /// Row versions and check constraints are SQL Server features; the in-memory provider used in
    /// development and tests ignores them, so they are applied only when the provider is relational.
    /// </summary>
    private void ApplySqlServerOnlyRules(ModelBuilder modelBuilder)
    {
        if (!Database.IsSqlServer()) return;

        modelBuilder.Entity<Product>().Property(p => p.RowVersion).IsRowVersion();
        modelBuilder.Entity<StockItem>().Property(s => s.RowVersion).IsRowVersion();
        modelBuilder.Entity<Order>().Property(o => o.RowVersion).IsRowVersion();

        // An approval request is decided exactly once. The row version is the database-side half of that
        // guarantee: a second approver holding a stale copy updates zero rows and fails loudly.
        modelBuilder.Entity<ApprovalRequest>().Property(a => a.RowVersion).IsRowVersion();

        // Order numbers come from this sequence instead of "highest existing + 1", which two concurrent
        // writers both read as the same number. The engine increments it under its own latch.
        modelBuilder.HasSequence<long>(OrderNumberGenerator.SequenceName).StartsAt(1).IncrementsBy(1);

        modelBuilder.Entity<StockItem>().ToTable(t =>
            t.HasCheckConstraint("CK_StockItems_Quantity", "[Quantity] >= 0"));
        modelBuilder.Entity<Product>().ToTable(t =>
            t.HasCheckConstraint("CK_Products_Prices", "[UnitPrice] >= 0 AND [CostPrice] >= 0"));
        modelBuilder.Entity<Order>().ToTable(t =>
            t.HasCheckConstraint("CK_Orders_Total", "[Total] >= 0"));
    }

    public override int SaveChanges()
    {
        ApplyAuditAndSoftDelete();
        return base.SaveChanges();
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        ApplyAuditAndSoftDelete();
        return base.SaveChangesAsync(cancellationToken);
    }

    private void ApplyAuditAndSoftDelete()
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var userId = _currentUser.UserId;
        var audits = new List<AuditLog>();

        foreach (var entry in ChangeTracker.Entries<BaseEntity>().ToList())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    if (entry.Entity.CreatedAt == default) entry.Entity.CreatedAt = now;
                    entry.Entity.CreatedBy ??= userId;
                    break;

                case EntityState.Modified:
                    entry.Entity.UpdatedAt = now;
                    entry.Entity.UpdatedBy = userId;
                    entry.Property(nameof(BaseEntity.CreatedAt)).IsModified = false;
                    entry.Property(nameof(BaseEntity.CreatedBy)).IsModified = false;
                    if (AuditPolicy.IsAudited(entry.Entity.GetType()))
                        audits.Add(BuildAudit(entry, "Update", now, userId, entry.Properties));
                    break;

                case EntityState.Deleted:
                    if (AuditPolicy.IsAudited(entry.Entity.GetType()))
                        audits.Add(BuildAudit(entry, "Delete", now, userId, entry.Properties));

                    entry.State = EntityState.Modified;
                    entry.Entity.IsDeleted = true;
                    entry.Entity.DeletedAt = now;
                    entry.Entity.UpdatedAt = now;
                    entry.Entity.UpdatedBy = userId;
                    break;
            }
        }

        if (audits.Count > 0) AuditLogs.AddRange(audits);
    }

    private AuditLog BuildAudit(
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<BaseEntity> entry,
        string action,
        DateTime now,
        Guid? userId,
        IEnumerable<Microsoft.EntityFrameworkCore.ChangeTracking.PropertyEntry> properties)
    {
        Dictionary<string, object?> oldValues;
        Dictionary<string, object?> newValues;

        if (action == "Delete")
        {
            // A delete has to be as readable as an edit. The row leaves every query when it is soft-deleted,
            // so this audit row is the only place its contents still exist: before is the row exactly as it
            // was, and after is the row as it now stands in the table, deleted. Only the audited catalogue's
            // own fields are copied, so a byte[] concurrency stamp never lands in a change list the
            // interface is asked to translate.
            var catalogue = AuditPolicy.AuditedFields(entry.Entity.GetType())
                .Select(field => field.Name)
                .ToHashSet(StringComparer.Ordinal);

            var fields = properties
                .Where(p => catalogue.Contains(p.Metadata.Name))
                .Where(p => !AuditPolicy.IsRedacted(p.Metadata.Name))
                .ToList();

            oldValues = fields.ToDictionary(p => p.Metadata.Name, p => p.OriginalValue);
            newValues = new Dictionary<string, object?>(oldValues, StringComparer.Ordinal)
            {
                [nameof(BaseEntity.IsDeleted)] = true,
                [nameof(BaseEntity.DeletedAt)] = now
            };
        }
        else
        {
            var changed = properties
                .Where(p => p.IsModified)
                .Where(p => !AuditPolicy.IsRedacted(p.Metadata.Name))
                .ToList();

            oldValues = changed.ToDictionary(p => p.Metadata.Name, p => p.OriginalValue);
            newValues = changed.ToDictionary(p => p.Metadata.Name, p => p.CurrentValue);
        }

        return new AuditLog
        {
            UserId = userId,
            Action = action,
            EntityName = entry.Entity.GetType().Name,
            EntityId = entry.Entity.Id.ToString(),
            OldValuesJson = JsonSerializer.Serialize(oldValues),
            NewValuesJson = JsonSerializer.Serialize(newValues),
            IpAddress = _currentUser.IpAddress,
            TraceId = _currentUser.TraceId,
            Timestamp = now
        };
    }
}

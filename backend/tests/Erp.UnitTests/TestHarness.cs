using System.Collections.Concurrent;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Models;
using Erp.Application.Common.Options;
using Erp.Application.Interfaces;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Erp.Infrastructure.Persistence;
using Erp.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Erp.UnitTests;

public class TestClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now = Now.Add(by);
}

public class FakeCurrentUser : ICurrentUserService
{
    public Guid? UserId { get; set; } = Guid.NewGuid();
    public string? Email { get; set; } = "tester@erp.local";
    public bool IsAuthenticated => UserId.HasValue;
    public string? IpAddress { get; set; } = "127.0.0.1";
    public string? TraceId { get; set; } = "test-trace";
    public IReadOnlyCollection<string> Roles { get; set; } = Array.Empty<string>();
    public IReadOnlyCollection<string> Permissions { get; set; } = Array.Empty<string>();
    public bool HasPermission(string permission) => Permissions.Contains(permission);
}

public class FakeBus : IMessageBus
{
    public List<(string RoutingKey, object Event)> Published { get; } = new();

    public Task PublishAsync<T>(T integrationEvent, string routingKey, CancellationToken ct = default) where T : class
    {
        Published.Add((routingKey, integrationEvent));
        return Task.CompletedTask;
    }
}

public class FakeCache : ICacheService
{
    private readonly ConcurrentDictionary<string, object?> _store = new();
    public int Hits { get; private set; }
    public int Misses { get; private set; }

    public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        if (_store.TryGetValue(key, out var value) && value is T typed)
        {
            Hits++;
            return Task.FromResult<T?>(typed);
        }

        Misses++;
        return Task.FromResult<T?>(default);
    }

    public Task SetAsync<T>(string key, T value, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        _store[key] = value;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key, CancellationToken ct = default)
    {
        _store.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public async Task<T> GetOrSetAsync<T>(string key, Func<CancellationToken, Task<T>> factory, TimeSpan? ttl = null, CancellationToken ct = default)
    {
        var cached = await GetAsync<T>(key, ct);
        if (cached is not null) return cached;

        var value = await factory(ct);
        await SetAsync(key, value, ttl, ct);
        return value;
    }

    public bool Contains(string key) => _store.ContainsKey(key);
}

public class FakeNotifications : INotificationService
{
    public List<(Guid UserId, string Title)> Sent { get; } = new();
    public List<(IEnumerable<string> Roles, string Title)> SentToRoles { get; } = new();

    /// <summary>What each push carried besides the text, so a test can assert the client gets a code and facts.</summary>
    public List<(string? ReasonCode, IReadOnlyDictionary<string, string?>? Details)> Payloads { get; } = new();

    public Task<Erp.Application.DTOs.Governance.NotificationDto> SendAsync(
        Guid userId, string title, string body, NotificationType type,
        string? reasonCode = null, IReadOnlyDictionary<string, string?>? details = null,
        CancellationToken ct = default)
    {
        Sent.Add((userId, title));
        Payloads.Add((reasonCode, details));
        return Task.FromResult(new Erp.Application.DTOs.Governance.NotificationDto(
            Guid.NewGuid(), title, body, type.ToString(), false, DateTime.UtcNow, null, reasonCode, details));
    }

    public Task<int> SendToRolesAsync(
        IEnumerable<string> roleNames, string title, string body, NotificationType type,
        string? reasonCode = null, IReadOnlyDictionary<string, string?>? details = null,
        CancellationToken ct = default)
    {
        SentToRoles.Add((roleNames, title));
        Payloads.Add((reasonCode, details));
        return Task.FromResult(1);
    }

    public Task<int> SendToBranchAsync(
        Guid branchId, string title, string body, NotificationType type,
        string? reasonCode = null, IReadOnlyDictionary<string, string?>? details = null,
        CancellationToken ct = default) =>
        Task.FromResult(1);

    public Task<PagedResult<Erp.Application.DTOs.Governance.NotificationDto>> GetMineAsync(Erp.Application.DTOs.Governance.NotificationQuery query, CancellationToken ct = default) =>
        Task.FromResult(new PagedResult<Erp.Application.DTOs.Governance.NotificationDto>());

    public Task<Erp.Application.DTOs.Governance.NotificationDto> MarkReadAsync(Guid id, CancellationToken ct = default) =>
        throw new NotImplementedException();

    public Task<int> MarkAllReadAsync(CancellationToken ct = default) => Task.FromResult(0);
}

/// <summary>
/// <summary>
/// Captures what would have been pushed to the order screens, so a test can assert on the payload the
/// client would actually receive rather than on the fact that some method was called.
/// </summary>
public class FakeOrderRealtime : IOrderRealtimeNotifier
{
    private readonly object _gate = new();

    public List<OrderRealtimeUpdate> Published { get; } = new();

    public Task PublishAsync(OrderRealtimeUpdate update, CancellationToken ct = default)
    {
        lock (_gate) Published.Add(update);
        return Task.CompletedTask;
    }

    public OrderRealtimeUpdate? Last
    {
        get { lock (_gate) return Published.LastOrDefault(); }
    }
}

/// Order numbers for the in-memory tests: a process-wide counter, so numbers are unique and a test never
/// depends on what the database happens to hold. The real generator is exercised in OrderNumberTests.
/// </summary>
public class FakeOrderNumbers : IOrderNumberGenerator
{
    private static long _counter;

    public List<string> Issued { get; } = new();

    public Task<string> NextAsync(CancellationToken ct = default)
    {
        var number = $"ORD-TEST-{Interlocked.Increment(ref _counter):00000}";
        lock (Issued) Issued.Add(number);
        return Task.FromResult(number);
    }
}

/// <summary>Real DbContext on the in-memory provider, with the real repositories and unit of work.</summary>
public sealed class TestDb : IDisposable
{
    public AppDbContext Context { get; }
    public UnitOfWork Uow { get; }
    public FakeCurrentUser CurrentUser { get; } = new();
    public TestClock Clock { get; } = new();
    public FakeOrderNumbers OrderNumbers { get; } = new();

    public TestDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"erp-tests-{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        Context = new AppDbContext(options, CurrentUser, Clock);
        Uow = new UnitOfWork(Context);
    }

    public async Task<Branch> SeedBranchAsync(string code = "CAI")
    {
        var branch = new Branch { Code = code, Name = $"{code} Branch" };
        var warehouse = new Warehouse { Code = $"{code}-W1", Name = $"{code} Warehouse", Branch = branch };
        Context.Branches.Add(branch);
        Context.Warehouses.Add(warehouse);
        await Context.SaveChangesAsync();
        return branch;
    }

    public async Task<(Product Product, Warehouse Warehouse)> SeedProductAsync(Branch branch, int stock = 100, int reorderLevel = 5)
    {
        var category = new Category { Name = $"Cat-{Guid.NewGuid():N}" };
        var product = new Product
        {
            Sku = $"SKU-{Guid.NewGuid():N}"[..12], Name = "Test product", Category = category,
            UnitPrice = 100m, CostPrice = 60m, ReorderLevel = reorderLevel
        };
        var warehouse = Context.Warehouses.Local.First(w => w.BranchId == branch.Id);

        Context.Categories.Add(category);
        Context.Products.Add(product);
        Context.StockItems.Add(new StockItem { Product = product, Warehouse = warehouse, Quantity = stock });
        await Context.SaveChangesAsync();
        return (product, warehouse);
    }

    public async Task<User> SeedUserAsync(string email, string password, params string[] roles)
    {
        var hasher = new Erp.Infrastructure.Identity.PasswordHasher();
        var user = new User { Email = email, FullName = "Test User", PasswordHash = hasher.Hash(password), IsActive = true };

        foreach (var roleName in roles)
        {
            var role = await Context.Roles.FirstOrDefaultAsync(r => r.Name == roleName)
                       ?? new Role { Name = roleName, IsSystemRole = true };
            if (role.Id == Guid.Empty || Context.Entry(role).State == EntityState.Detached) Context.Roles.Add(role);
            user.UserRoles.Add(new UserRole { User = user, Role = role });
        }

        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        return user;
    }

    public void Dispose() => Context.Dispose();
}

public static class TestOptions
{
    public static JwtOptions Jwt => new()
    {
        Issuer = "erp-tests", Audience = "erp-tests", SigningKey = "unit-test-signing-key-at-least-32-characters",
        AccessTokenMinutes = 15, RefreshTokenDays = 7
    };

    public static SecurityOptions Security => new()
    {
        MaxFailedLoginAttempts = 5, LockoutMinutes = 15, PasswordResetTokenMinutes = 30, ExposeResetTokenInResponse = true
    };

    public static ApprovalOptions Approvals => new()
    {
        StockAdjustmentThreshold = 50, DiscountThresholdPercent = 10, CancelAfterConfirmationRequiresApproval = true
    };
}

public class FakeApprovals : IApprovalService
{
    public List<(string EntityType, Guid EntityId, string Action, Guid RequestedBy)> Requested { get; } = new();

    /// <summary>The requirement each request was raised with, so a test can assert who it escalated to.</summary>
    public List<Erp.Domain.Approvals.ApprovalRequirement> Requirements { get; } = new();

    /// <summary>The reason code and facts each request was raised with.</summary>
    public List<Erp.Domain.Approvals.ApprovalDetails?> Details { get; } = new();

    /// <summary>What was passed as the comment: a person's words, or nothing.</summary>
    public List<string?> Comments { get; } = new();

    public Task<PagedResult<Erp.Application.DTOs.Governance.ApprovalDto>> GetPagedAsync(Erp.Application.DTOs.Governance.ApprovalQuery query, CancellationToken ct = default) =>
        Task.FromResult(new PagedResult<Erp.Application.DTOs.Governance.ApprovalDto>());

    public Task<Erp.Application.DTOs.Governance.ApprovalDto> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        throw new NotImplementedException();

    public Task<Erp.Application.DTOs.Governance.ApprovalDto> CreateAsync(Erp.Application.DTOs.Governance.CreateApprovalRequest request, CancellationToken ct = default) =>
        throw new NotImplementedException();

    public Task<Erp.Application.DTOs.Governance.ApprovalDto> RequestAsync(string entityType, Guid entityId, string action, string? payloadJson,
        string? comments, Guid requestedByUserId, CancellationToken ct = default) =>
        RequestAsync(entityType, entityId, action, payloadJson, comments, requestedByUserId,
            Erp.Domain.Approvals.ApprovalRequirement.NotRequired, null, ct);

    public Task<Erp.Application.DTOs.Governance.ApprovalDto> RequestAsync(string entityType, Guid entityId, string action, string? payloadJson,
        string? comments, Guid requestedByUserId, Erp.Domain.Approvals.ApprovalRequirement requirement,
        Erp.Domain.Approvals.ApprovalDetails? details = null, CancellationToken ct = default)
    {
        Requested.Add((entityType, entityId, action, requestedByUserId));
        Requirements.Add(requirement);
        Details.Add(details);
        Comments.Add(comments);
        return Task.FromResult(new Erp.Application.DTOs.Governance.ApprovalDto(Guid.NewGuid(), entityType, entityId, action,
            requestedByUserId, "Requester", "Pending", null, null, null, comments, null, payloadJson, DateTime.UtcNow,
            requirement.RequiredApprovalLevel, null, false, details?.ReasonCode, details?.Facts));
    }

    public Task<Erp.Application.DTOs.Governance.ApprovalDto> ApproveAsync(Guid id, Erp.Application.DTOs.Governance.DecideApprovalRequest request, CancellationToken ct = default) =>
        throw new NotImplementedException();

    public Task<Erp.Application.DTOs.Governance.ApprovalDto> RejectAsync(Guid id, Erp.Application.DTOs.Governance.DecideApprovalRequest request, CancellationToken ct = default) =>
        throw new NotImplementedException();
}

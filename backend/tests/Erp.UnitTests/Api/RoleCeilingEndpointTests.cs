using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Application.Common.Models;
using Erp.Application.DTOs.Auth;
using Erp.Application.DTOs.Catalog;
using Erp.Application.DTOs.Governance;
using Erp.Application.DTOs.Organization;
using Erp.Application.DTOs.Roles;
using Erp.Application.DTOs.Sales;
using Xunit;

namespace Erp.UnitTests.Api;

/// <summary>
/// The ceiling contract the front-end wires the roles and approvals screens to, over the real API host:
/// reading the ceilings, editing one, and watching the next order change hands because of it.
///
/// Each test builds its own host, because these tests edit role ceilings and must not leak that into
/// another test's database.
/// </summary>
public class RoleCeilingEndpointTests
{
    private const string AdminEmail = ErpApiFactory.AdminEmail;
    private const string AdminPassword = ErpApiFactory.AdminPassword;

    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private sealed record Session(ErpApiFactory Factory, HttpClient Anonymous);

    private static Session Start()
    {
        var factory = new ErpApiFactory();
        factory.EnsureSeeded();
        return new Session(factory, factory.CreateClient());
    }

    private async Task<string> TokenAsync(Session session, string email, string password)
    {
        var response = await session.Anonymous.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(_json);
        return auth!.AccessToken;
    }

    private Task<string> AdminAsync(Session session) => TokenAsync(session, AdminEmail, AdminPassword);

    private Task<string> ForRoleAsync(Session session, string role)
    {
        var user = ErpApiFactory.Users.First(u => u.Role == role);
        return TokenAsync(session, user.Email, user.Password);
    }

    private HttpClient As(Session session, string token)
    {
        var client = session.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<List<RoleDto>> RolesAsync(Session session, HttpClient admin)
    {
        var roles = await admin.GetFromJsonAsync<List<RoleDto>>("/api/v1/roles", _json);
        Assert.NotNull(roles);
        return roles!;
    }

    private sealed record SalesContext(Guid BranchId, Guid WarehouseId, Guid CustomerId);

    private async Task<SalesContext> ContextAsync(HttpClient admin)
    {
        var warehouses = await admin.GetFromJsonAsync<PagedResult<WarehouseDto>>("/api/v1/warehouses?pageSize=50", _json);
        var warehouse = warehouses!.Items.First(w => w.Code == "CAI-W1");
        var customers = await admin.GetFromJsonAsync<PagedResult<CustomerDto>>("/api/v1/customers?pageSize=50", _json);

        return new SalesContext(warehouse.BranchId, warehouse.Id, customers!.Items.First().Id);
    }

    private async Task<Guid> NewProductAsync(HttpClient admin, decimal price = 100m)
    {
        var categories = await admin.GetFromJsonAsync<List<CategoryDto>>("/api/v1/categories", _json);
        var sku = $"CEI-{Guid.NewGuid():N}"[..12];

        var response = await admin.PostAsJsonAsync("/api/v1/products", new
        {
            sku,
            name = $"Ceiling product {sku}",
            description = (string?)null,
            categoryId = categories!.First().Id,
            unitPrice = price,
            costPrice = price / 2,
            reorderLevel = 0
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ProductDto>(_json))!.Id;
    }

    private static Task<HttpResponseMessage> CreateOrderAsync(
        HttpClient client, SalesContext context, Guid productId, int quantity, decimal? discount) =>
        client.PostAsJsonAsync("/api/v1/orders", new
        {
            customerId = context.CustomerId,
            branchId = context.BranchId,
            warehouseId = context.WarehouseId,
            items = new[] { new { productId, quantity, unitPrice = (decimal?)null } },
            discount,
            tax = (decimal?)null,
            notes = (string?)null
        });

    private async Task<List<ApprovalDto>> PendingApprovalsAsync(HttpClient admin)
    {
        var page = await admin.GetFromJsonAsync<PagedResult<ApprovalDto>>(
            "/api/v1/approvals?status=Pending&entityType=Order&pageSize=100", _json);

        return page!.Items.ToList();
    }

    // ---- reading the ceilings ------------------------------------------------------------------

    [Fact]
    public async Task Roles_ExposeTheConfirmedCeilingsAsData()
    {
        using var factory = new ErpApiFactory();
        factory.EnsureSeeded();
        var session = new Session(factory, factory.CreateClient());
        var admin = As(session, await AdminAsync(session));

        var roles = await RolesAsync(session, admin);

        var sales = roles.Single(r => r.Name == "SalesAgent");
        Assert.Equal(5m, sales.MaxDiscountPercent);
        Assert.Equal(5000m, sales.MaxOrderTotal);

        var branch = roles.Single(r => r.Name == "BranchManager");
        Assert.Equal(15m, branch.MaxDiscountPercent);
        Assert.Equal(50000m, branch.MaxOrderTotal);

        var general = roles.Single(r => r.Name == "GeneralManager");
        Assert.Null(general.MaxDiscountPercent);
        Assert.Null(general.MaxOrderTotal);

        // The ladder is what escalation walks: the general manager above the branch manager above the
        // salesperson, and every one of those figures is on the role record.
        Assert.True(general.ApprovalLevel > branch.ApprovalLevel);
        Assert.True(branch.ApprovalLevel > sales.ApprovalLevel);
    }

    [Fact]
    public async Task ApprovalChain_IsOrderedAndSaysWhoCanActuallyDecide()
    {
        using var factory = new ErpApiFactory();
        factory.EnsureSeeded();
        var session = new Session(factory, factory.CreateClient());
        var admin = As(session, await AdminAsync(session));

        var chain = await admin.GetFromJsonAsync<List<ApprovalChainEntryDto>>("/api/v1/roles/approval-chain", _json);

        Assert.NotNull(chain);
        var levels = chain!.Select(c => c.ApprovalLevel).ToList();
        Assert.Equal(levels.OrderBy(l => l), levels);

        // A salesperson is on the ladder because it has a ceiling, but it holds no decide permission, so
        // nothing is ever escalated to it. The rungs above it do decide.
        var salesEntry = chain.Single(c => c.RoleName == "SalesAgent");
        Assert.False(salesEntry.CanDecide);
        Assert.True(chain.Single(c => c.RoleName == "BranchManager").CanDecide);
        Assert.True(chain.Single(c => c.RoleName == "GeneralManager").CanDecide);

        var sales = chain.Single(c => c.RoleName == "SalesAgent");
        var branch = chain.Single(c => c.RoleName == "BranchManager");
        var general = chain.Single(c => c.RoleName == "GeneralManager");

        Assert.Equal(5m, sales.MaxDiscountPercent);
        Assert.Equal(5000m, sales.MaxOrderTotal);
        Assert.Equal(15m, branch.MaxDiscountPercent);
        Assert.Equal(50000m, branch.MaxOrderTotal);
        Assert.Null(general.MaxDiscountPercent);
        Assert.Null(general.MaxOrderTotal);
    }

    // ---- editing one, and the next order feeling it ---------------------------------------------

    [Fact]
    public async Task EditingACeilingOverHttp_ChangesTheNextOrder()
    {
        using var factory = new ErpApiFactory();
        factory.EnsureSeeded();
        var session = new Session(factory, factory.CreateClient());

        var admin = As(session, await AdminAsync(session));
        var sales = As(session, await ForRoleAsync(session, "SalesAgent"));
        var context = await ContextAsync(admin);
        var productId = await NewProductAsync(admin);

        var salesRole = (await RolesAsync(session, admin)).Single(r => r.Name == "SalesAgent");

        // A 20% discount is far above the seeded 5%, so it would normally need the branch manager.
        var beforeEdit = await CreateOrderAsync(sales, context, productId, 10, discount: 200m);
        Assert.Equal(HttpStatusCode.Created, beforeEdit.StatusCode);
        var escalated = await beforeEdit.Content.ReadFromJsonAsync<OrderDto>(_json);
        var pendingBefore = await PendingApprovalsAsync(admin);
        Assert.Contains(pendingBefore, a => a.EntityId == escalated!.Id);

        try
        {
            // The roles screen lifts the salesperson ceiling to 40%.
            var updated = await admin.PutAsJsonAsync($"/api/v1/roles/{salesRole.Id}/ceiling", new
            {
                maxDiscountPercent = 40m,
                maxOrderTotal = 1_000_000m,
                approvalLevel = salesRole.ApprovalLevel
            });
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
            var ceiling = await updated.Content.ReadFromJsonAsync<RoleDto>(_json);
            Assert.Equal(40m, ceiling!.MaxDiscountPercent);
            Assert.Equal(1_000_000m, ceiling.MaxOrderTotal);

            // The very next order with the same discount goes through untouched.
            var afterEdit = await CreateOrderAsync(sales, context, productId, 10, discount: 200m);
            Assert.Equal(HttpStatusCode.Created, afterEdit.StatusCode);
            var wavedThrough = await afterEdit.Content.ReadFromJsonAsync<OrderDto>(_json);
            var pendingAfter = await PendingApprovalsAsync(admin);
            Assert.DoesNotContain(pendingAfter, a => a.EntityId == wavedThrough!.Id);
        }
        finally
        {
            // Put the company's confirmed ceiling back: the tests in this file share one host.
            await admin.PutAsJsonAsync($"/api/v1/roles/{salesRole.Id}/ceiling", new
            {
                maxDiscountPercent = 5m,
                maxOrderTotal = 5000m,
                approvalLevel = salesRole.ApprovalLevel
            });
        }
    }

    [Fact]
    public async Task AnOrderOverTheCeiling_IsWaitingOnTheBranchManagerWithTheLevelRecorded()
    {
        using var factory = new ErpApiFactory();
        factory.EnsureSeeded();
        var session = new Session(factory, factory.CreateClient());

        var admin = As(session, await AdminAsync(session));
        var sales = As(session, await ForRoleAsync(session, "SalesAgent"));
        var context = await ContextAsync(admin);
        var productId = await NewProductAsync(admin);

        var created = await CreateOrderAsync(sales, context, productId, 10, discount: 60m);
        var order = await created.Content.ReadFromJsonAsync<OrderDto>(_json);

        var pending = (await PendingApprovalsAsync(admin)).Single(a => a.EntityId == order!.Id);

        Assert.Equal("order.discount", pending.Action);
        Assert.Equal("Pending", pending.Status);
        Assert.Contains("BranchManager", pending.AwaitingRoles!);
        Assert.True(pending.RequiredApprovalLevel > 0);

        // The branch manager sees it in their own inbox and is allowed to decide it.
        var manager = As(session, await ForRoleAsync(session, "BranchManager"));
        var inbox = await manager.GetFromJsonAsync<PagedResult<ApprovalDto>>(
            "/api/v1/approvals?awaitingMe=true&pageSize=100", _json);
        var mine = inbox!.Items.Single(a => a.Id == pending.Id);
        Assert.True(mine.CanDecide);

        var decided = await manager.PostAsJsonAsync($"/api/v1/approvals/{pending.Id}/approve",
            new { comments = "fine at this size" });
        Assert.Equal(HttpStatusCode.OK, decided.StatusCode);
    }

    // ---- who may decide ------------------------------------------------------------------------

    [Fact]
    public async Task ARequestAboveTheBranchManagersCeiling_CannotBeDecidedByTheBranchManager()
    {
        using var factory = new ErpApiFactory();
        factory.EnsureSeeded();
        var session = new Session(factory, factory.CreateClient());

        var admin = As(session, await AdminAsync(session));
        var sales = As(session, await ForRoleAsync(session, "SalesAgent"));
        var manager = As(session, await ForRoleAsync(session, "BranchManager"));
        var context = await ContextAsync(admin);
        var productId = await NewProductAsync(admin);

        // 60,000 is over the branch manager's 50,000, so it belongs to the general manager.
        var created = await CreateOrderAsync(sales, context, productId, 600, discount: null);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = await created.Content.ReadFromJsonAsync<OrderDto>(_json);

        var pending = (await PendingApprovalsAsync(admin)).Single(a => a.EntityId == order!.Id);
        Assert.Contains("GeneralManager", pending.AwaitingRoles!);

        var refused = await manager.PostAsJsonAsync($"/api/v1/approvals/{pending.Id}/approve",
            new { comments = "I'll take it" });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        // Still pending: the refusal changed nothing.
        var stillPending = (await PendingApprovalsAsync(admin)).Single(a => a.Id == pending.Id);
        Assert.Equal("Pending", stillPending.Status);

        // The top of the ladder decides it.
        var approved = await admin.PostAsJsonAsync($"/api/v1/approvals/{pending.Id}/approve",
            new { comments = "approved by the top" });
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var decided = await approved.Content.ReadFromJsonAsync<ApprovalDto>(_json);
        Assert.Equal("Approved", decided!.Status);
    }

    [Fact]
    public async Task EditingACeiling_RequiresRolesWrite()
    {
        using var factory = new ErpApiFactory();
        factory.EnsureSeeded();
        var session = new Session(factory, factory.CreateClient());

        var admin = As(session, await AdminAsync(session));
        var salesRole = (await RolesAsync(session, admin)).Single(r => r.Name == "SalesAgent");

        var sales = As(session, await ForRoleAsync(session, "SalesAgent"));
        var response = await sales.PutAsJsonAsync($"/api/v1/roles/{salesRole.Id}/ceiling", new
        {
            maxDiscountPercent = 100m,
            maxOrderTotal = (decimal?)null,
            approvalLevel = 99
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        // And the ceiling really is unchanged.
        var after = (await RolesAsync(session, admin)).Single(r => r.Name == "SalesAgent");
        Assert.Equal(5m, after.MaxDiscountPercent);
        Assert.Equal(5000m, after.MaxOrderTotal);
    }

    [Fact]
    public async Task EditingACeiling_RejectsAnImpossibleFigure()
    {
        using var factory = new ErpApiFactory();
        factory.EnsureSeeded();
        var session = new Session(factory, factory.CreateClient());

        var admin = As(session, await AdminAsync(session));
        var salesRole = (await RolesAsync(session, admin)).Single(r => r.Name == "SalesAgent");

        var response = await admin.PutAsJsonAsync($"/api/v1/roles/{salesRole.Id}/ceiling", new
        {
            maxDiscountPercent = 140m,
            maxOrderTotal = 5000m,
            approvalLevel = 10
        });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadAsStringAsync();
        Assert.Contains("invalid_discount_ceiling", problem);
    }
}

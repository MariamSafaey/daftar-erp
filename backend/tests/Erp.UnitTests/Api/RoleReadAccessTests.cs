using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Application.Common.Models;
using Erp.Application.DTOs.Auth;
using Erp.Application.DTOs.Catalog;
using Erp.Application.DTOs.Organization;
using Erp.Application.DTOs.Roles;
using Erp.Application.DTOs.Sales;
using Xunit;

namespace Erp.UnitTests.Api;

/// <summary>
/// The permission matrix, as each role actually meets it: every role can read what its own screens call, and
/// is refused what it has no business seeing. This exists because a salesperson could not raise an order at
/// all - its new-order drawer calls /customers, /branches and /warehouses, and two of the three were closed.
/// </summary>
public class RoleReadAccessTests
{
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private static async Task<HttpClient> AsRoleAsync(string role, JsonSerializerOptions json)
    {
        var factory = new ErpApiFactory();
        factory.EnsureSeeded();
        var client = factory.CreateClient();

        var user = ErpApiFactory.Users.First(u => u.Role == role);
        var response = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = user.Email, password = user.Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(json);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    // ---- reads each role's own workflow needs --------------------------------------------------

    [Theory]
    // A salesperson raises orders: the drawer needs customers, the branch, the warehouse, the catalogue.
    [InlineData("SalesAgent", "/api/v1/customers", HttpStatusCode.OK)]
    [InlineData("SalesAgent", "/api/v1/branches", HttpStatusCode.OK)]
    [InlineData("SalesAgent", "/api/v1/warehouses", HttpStatusCode.OK)]
    [InlineData("SalesAgent", "/api/v1/products", HttpStatusCode.OK)]
    [InlineData("SalesAgent", "/api/v1/stock", HttpStatusCode.OK)]
    [InlineData("SalesAgent", "/api/v1/orders", HttpStatusCode.OK)]
    // A warehouse keeper fulfils orders and moves stock between warehouses.
    [InlineData("WarehouseKeeper", "/api/v1/branches", HttpStatusCode.OK)]
    [InlineData("WarehouseKeeper", "/api/v1/warehouses", HttpStatusCode.OK)]
    [InlineData("WarehouseKeeper", "/api/v1/products", HttpStatusCode.OK)]
    [InlineData("WarehouseKeeper", "/api/v1/stock", HttpStatusCode.OK)]
    [InlineData("WarehouseKeeper", "/api/v1/orders", HttpStatusCode.OK)]
    // A branch manager runs a branch end to end.
    [InlineData("BranchManager", "/api/v1/customers", HttpStatusCode.OK)]
    [InlineData("BranchManager", "/api/v1/branches", HttpStatusCode.OK)]
    [InlineData("BranchManager", "/api/v1/warehouses", HttpStatusCode.OK)]
    [InlineData("BranchManager", "/api/v1/employees", HttpStatusCode.OK)]
    [InlineData("BranchManager", "/api/v1/products", HttpStatusCode.OK)]
    [InlineData("BranchManager", "/api/v1/stock", HttpStatusCode.OK)]
    [InlineData("BranchManager", "/api/v1/orders", HttpStatusCode.OK)]
    [InlineData("BranchManager", "/api/v1/approvals", HttpStatusCode.OK)]
    [InlineData("BranchManager", "/api/v1/reports/sales-summary", HttpStatusCode.OK)]
    // A branch manager opens the ceilings screen: the ladder, the roles behind it and the permission list.
    // Read only, and the write paths below stay closed.
    [InlineData("BranchManager", "/api/v1/roles", HttpStatusCode.OK)]
    [InlineData("BranchManager", "/api/v1/roles/approval-chain", HttpStatusCode.OK)]
    [InlineData("BranchManager", "/api/v1/permissions", HttpStatusCode.OK)]
    // The general manager sits above the branch managers on the same ladder, so it reads it too.
    [InlineData("GeneralManager", "/api/v1/roles", HttpStatusCode.OK)]
    [InlineData("GeneralManager", "/api/v1/roles/approval-chain", HttpStatusCode.OK)]
    // An accountant's report screen filters by branch.
    [InlineData("Accountant", "/api/v1/branches", HttpStatusCode.OK)]
    [InlineData("Accountant", "/api/v1/orders", HttpStatusCode.OK)]
    [InlineData("Accountant", "/api/v1/reports/sales-summary", HttpStatusCode.OK)]
    [InlineData("Accountant", "/api/v1/audit-logs", HttpStatusCode.OK)]
    // An auditor reads everything and writes nothing.
    [InlineData("Auditor", "/api/v1/users", HttpStatusCode.OK)]
    [InlineData("Auditor", "/api/v1/roles", HttpStatusCode.OK)]
    [InlineData("Auditor", "/api/v1/branches", HttpStatusCode.OK)]
    [InlineData("Auditor", "/api/v1/warehouses", HttpStatusCode.OK)]
    [InlineData("Auditor", "/api/v1/orders", HttpStatusCode.OK)]
    [InlineData("Auditor", "/api/v1/audit-logs", HttpStatusCode.OK)]
    public async Task EachRole_CanReadWhatItsWorkflowNeeds(string role, string path, HttpStatusCode expected)
    {
        var client = await AsRoleAsync(role, _json);

        var response = await client.GetAsync(path);

        Assert.Equal(expected, response.StatusCode);
    }

    // ---- and is refused what it has no business seeing -----------------------------------------

    [Theory]
    [InlineData("SalesAgent", "/api/v1/users", HttpStatusCode.Forbidden)]
    [InlineData("SalesAgent", "/api/v1/roles", HttpStatusCode.Forbidden)]
    [InlineData("SalesAgent", "/api/v1/audit-logs", HttpStatusCode.Forbidden)]
    [InlineData("SalesAgent", "/api/v1/reports/sales-summary", HttpStatusCode.Forbidden)]
    [InlineData("WarehouseKeeper", "/api/v1/users", HttpStatusCode.Forbidden)]
    [InlineData("WarehouseKeeper", "/api/v1/roles", HttpStatusCode.Forbidden)]
    [InlineData("WarehouseKeeper", "/api/v1/audit-logs", HttpStatusCode.Forbidden)]
    [InlineData("WarehouseKeeper", "/api/v1/reports/sales-summary", HttpStatusCode.Forbidden)]
    [InlineData("BranchManager", "/api/v1/users", HttpStatusCode.Forbidden)]
    [InlineData("BranchManager", "/api/v1/audit-logs", HttpStatusCode.Forbidden)]
    [InlineData("GeneralManager", "/api/v1/users", HttpStatusCode.Forbidden)]
    [InlineData("Accountant", "/api/v1/users", HttpStatusCode.Forbidden)]
    [InlineData("Accountant", "/api/v1/roles", HttpStatusCode.Forbidden)]
    public async Task EachRole_IsRefusedWhatItShouldNotSee(string role, string path, HttpStatusCode expected)
    {
        var client = await AsRoleAsync(role, _json);

        var response = await client.GetAsync(path);

        Assert.Equal(expected, response.StatusCode);
    }

    // ---- reading the ladder does not open the ladder ----------------------------------------------

    [Theory]
    [InlineData("BranchManager")]
    [InlineData("GeneralManager")]
    public async Task AManagerWhoReadsTheLadder_CannotChangeACeilingOrItsPermissions(string role)
    {
        var client = await AsRoleAsync(role, _json);

        var roles = await client.GetFromJsonAsync<IReadOnlyList<RoleDto>>("/api/v1/roles", _json);
        var sales = roles!.First(r => r.Name == "SalesAgent");

        var ceiling = await client.PutAsJsonAsync($"/api/v1/roles/{sales.Id}/ceiling",
            new { maxDiscountPercent = 90m, maxOrderTotal = 9000000m, approvalLevel = 5 });
        var permissions = await client.PutAsJsonAsync($"/api/v1/roles/{sales.Id}/permissions",
            new { permissions = new[] { "users.write" } });

        Assert.Equal(HttpStatusCode.Forbidden, ceiling.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, permissions.StatusCode);

        // And the ceiling really did not move.
        var after = await client.GetFromJsonAsync<IReadOnlyList<RoleDto>>("/api/v1/roles", _json);
        Assert.Equal(5m, after!.First(r => r.Name == "SalesAgent").MaxDiscountPercent);
    }

    // ---- writes stay closed ---------------------------------------------------------------------

    [Theory]
    [InlineData("SalesAgent")]
    [InlineData("WarehouseKeeper")]
    [InlineData("BranchManager")]
    [InlineData("Accountant")]
    [InlineData("Auditor")]
    public async Task NoRoleButAnAdministrator_CanWriteABranch(string role)
    {
        var client = await AsRoleAsync(role, _json);

        var response = await client.PostAsJsonAsync("/api/v1/branches",
            new { code = "X1", name = "Not allowed", address = (string?)null, phoneNumber = (string?)null });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    // A branch manager holds stock.adjust on purpose: it signs off the corrections its branch makes.
    [InlineData("SalesAgent")]
    [InlineData("Accountant")]
    [InlineData("Auditor")]
    public async Task RolesWithoutStockAdjust_CannotAdjustStock(string role)
    {
        var client = await AsRoleAsync(role, _json);

        var response = await client.PostAsJsonAsync("/api/v1/stock/adjustments",
            new { productId = Guid.NewGuid(), warehouseId = Guid.NewGuid(), quantity = 1, type = 0, reference = (string?)null, notes = (string?)null });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ---- the bug that started this: a salesperson raising a real order --------------------------

    [Fact]
    public async Task ASalesperson_CanFillTheNewOrderDrawerAndRaiseAnOrder()
    {
        var factory = new ErpApiFactory();
        factory.EnsureSeeded();
        var sales = factory.CreateClient();

        var user = ErpApiFactory.Users.First(u => u.Role == "SalesAgent");
        var login = await sales.PostAsJsonAsync("/api/v1/auth/login", new { email = user.Email, password = user.Password });
        var auth = await login.Content.ReadFromJsonAsync<AuthResponse>(_json);
        sales.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);

        // The three selects of the drawer, as the screen would load them.
        var customers = await sales.GetFromJsonAsync<PagedResult<CustomerDto>>("/api/v1/customers?pageSize=50", _json);
        var warehouses = await sales.GetFromJsonAsync<PagedResult<WarehouseDto>>("/api/v1/warehouses?pageSize=50", _json);
        var branches = await sales.GetFromJsonAsync<PagedResult<BranchDto>>("/api/v1/branches?pageSize=50", _json);
        var products = await sales.GetFromJsonAsync<PagedResult<ProductDto>>("/api/v1/products?pageSize=50", _json);

        Assert.NotEmpty(customers!.Items);
        Assert.NotEmpty(warehouses!.Items);
        Assert.NotEmpty(branches!.Items);
        Assert.NotEmpty(products!.Items);

        var warehouse = warehouses.Items.First(w => w.Code == "CAI-W1");
        var created = await sales.PostAsJsonAsync("/api/v1/orders", new
        {
            customerId = customers.Items.First().Id,
            branchId = warehouse.BranchId,
            warehouseId = warehouse.Id,
            items = new[] { new { productId = products.Items.First().Id, quantity = 1, unitPrice = (decimal?)null } },
            discount = (decimal?)null,
            tax = (decimal?)null,
            notes = "raised by the salesperson's own drawer"
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = await created.Content.ReadFromJsonAsync<OrderDto>(_json);
        Assert.Equal(warehouse.BranchId, order!.BranchId);
        Assert.Equal(warehouse.Id, order.WarehouseId);
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Application.Common.Models;
using Erp.Application.DTOs.Auth;
using Erp.Application.DTOs.Catalog;
using Erp.Application.DTOs.Organization;
using Erp.Application.DTOs.Governance;
using Erp.Application.DTOs.Reports;
using Erp.Application.DTOs.Sales;
using Erp.Application.DTOs.Users;
using Xunit;

namespace Erp.UnitTests.Api;

/// <summary>
/// The endpoint layer: routing, JWT authentication, the permission policies, the paging envelope and
/// the RFC 7807 error contract, all over the real API host.
/// </summary>
public class EndpointTests : IClassFixture<ErpApiFactory>
{
    private readonly ErpApiFactory _factory;
    private readonly HttpClient _anonymous;
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public EndpointTests(ErpApiFactory factory)
    {
        _factory = factory;
        _factory.EnsureSeeded();
        _anonymous = factory.CreateClient();
    }

    // ---- helpers -------------------------------------------------------------------------------

    private static readonly Dictionary<string, string> Tokens = new();

    private async Task<string> TokenAsync(string email, string password)
    {
        if (Tokens.TryGetValue(email, out var cached)) return cached;

        var response = await _anonymous.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(_json);
        Assert.NotNull(auth);
        Tokens[email] = auth!.AccessToken;
        return auth.AccessToken;
    }

    private Task<string> AdminTokenAsync() => TokenAsync(ErpApiFactory.AdminEmail, ErpApiFactory.AdminPassword);

    private async Task<string> TokenForAsync(string role)
    {
        var user = ErpApiFactory.Users.First(u => u.Role == role);
        return await TokenAsync(user.Email, user.Password);
    }

    private HttpClient As(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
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
        var sku = $"TST-{Guid.NewGuid():N}"[..12];

        var response = await admin.PostAsJsonAsync("/api/v1/products", new
        {
            sku,
            name = $"Test product {sku}",
            description = (string?)null,
            categoryId = categories!.First().Id,
            unitPrice = price,
            costPrice = price / 2,
            reorderLevel = 0
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var product = await response.Content.ReadFromJsonAsync<ProductDto>(_json);
        return product!.Id;
    }

    private static Task<HttpResponseMessage> AdjustAsync(
        HttpClient client, Guid productId, Guid warehouseId, int quantity, int type) =>
        client.PostAsJsonAsync("/api/v1/stock/adjustments", new
        {
            productId, warehouseId, quantity, type,
            reference = (string?)null, notes = "endpoint test"
        });

    private async Task<int> QuantityAsync(HttpClient client, Guid productId, Guid warehouseId)
    {
        var levels = await client.GetFromJsonAsync<PagedResult<StockLevelDto>>(
            $"/api/v1/stock?productId={productId}&warehouseId={warehouseId}", _json);

        return levels!.Items.Single().Quantity;
    }

    private static Task<HttpResponseMessage> CreateOrderAsync(
        HttpClient client, SalesContext context, Guid productId, int quantity) =>
        client.PostAsJsonAsync("/api/v1/orders", new
        {
            customerId = context.CustomerId,
            branchId = context.BranchId,
            warehouseId = context.WarehouseId,
            items = new[] { new { productId, quantity, unitPrice = (decimal?)null } },
            discount = (decimal?)null,
            tax = (decimal?)null,
            notes = (string?)null
        });

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }

    private static string? CodeOf(JsonElement problem) =>
        problem.TryGetProperty("code", out var code) ? code.GetString() : null;

    // ---- the surface ---------------------------------------------------------------------------

    [Fact]
    public async Task Health_ReportsHealthy()
    {
        var response = await _anonymous.GetAsync("/healthz");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Swagger_ListsTheEndpointGroups()
    {
        var document = await _anonymous.GetStringAsync("/swagger/v1/swagger.json");

        Assert.Contains("/api/v1/stock/adjustments", document);
        Assert.Contains("/api/v1/approvals/{id}/approve", document);
        Assert.Contains("Bearer", document);
    }

    [Fact]
    public async Task Login_WithTheSeededAdmin_ReturnsRolesAndPermissions()
    {
        var response = await _anonymous.PostAsJsonAsync("/api/v1/auth/login",
            new { email = ErpApiFactory.AdminEmail, password = ErpApiFactory.AdminPassword });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(_json);

        Assert.NotNull(auth);
        Assert.False(string.IsNullOrWhiteSpace(auth!.AccessToken));
        Assert.Contains("SuperAdmin", auth.Roles);
        Assert.Contains("stock.adjust", auth.Permissions);
    }

    [Fact]
    public async Task Login_WithAWrongPassword_Returns401ProblemDetails()
    {
        var response = await _anonymous.PostAsJsonAsync("/api/v1/auth/login",
            new { email = ErpApiFactory.AdminEmail, password = "definitely-wrong" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var problem = await ProblemAsync(response);
        Assert.Equal("unauthorized", CodeOf(problem));
        Assert.True(problem.TryGetProperty("traceId", out _));
    }

    [Fact]
    public async Task Orders_WithoutAToken_Return401()
    {
        var response = await _anonymous.GetAsync("/api/v1/orders");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Users_ForAWarehouseKeeper_Return403()
    {
        var keeper = As(await TokenForAsync("WarehouseKeeper"));

        var response = await keeper.GetAsync("/api/v1/users");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Stock_ForAWarehouseKeeper_Returns200()
    {
        var keeper = As(await TokenForAsync("WarehouseKeeper"));

        var levels = await keeper.GetFromJsonAsync<PagedResult<StockLevelDto>>("/api/v1/stock?pageSize=5", _json);

        Assert.NotNull(levels);
        Assert.Equal(5, levels!.Items.Count);
        Assert.True(levels.TotalCount >= 5);
    }

    [Fact]
    public async Task AdjustingStock_AsAnAccountant_Returns403()
    {
        var admin = As(await AdminTokenAsync());
        var context = await ContextAsync(admin);
        var productId = await NewProductAsync(admin);
        var accountant = As(await TokenForAsync("Accountant"));

        var response = await AdjustAsync(accountant, productId, context.WarehouseId, 5, 0);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Products_ReturnThePagingEnvelope()
    {
        var admin = As(await AdminTokenAsync());

        var page = await admin.GetFromJsonAsync<PagedResult<ProductDto>>("/api/v1/products?page=1&pageSize=2", _json);

        Assert.NotNull(page);
        Assert.Equal(2, page!.Items.Count);
        Assert.Equal(1, page.Page);
        Assert.Equal(2, page.PageSize);
        Assert.True(page.TotalCount > 2);
        Assert.True(page.HasNext);
        Assert.False(page.HasPrevious);
    }

    [Fact]
    public async Task UnknownOrder_Returns404()
    {
        var admin = As(await AdminTokenAsync());

        var response = await admin.GetAsync($"/api/v1/orders/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("not_found", CodeOf(await ProblemAsync(response)));
    }

    // ---- registration is closed (finding 04) ---------------------------------------------------

    [Fact]
    public async Task Register_Anonymous_Returns401AndCreatesNothing()
    {
        var email = $"anon-{Guid.NewGuid():N}@erp.local";

        var response = await _anonymous.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password = "Password1", fullName = "Anon", phoneNumber = (string?)null });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        // Prove nothing was created: an administrator cannot find the address afterwards.
        var admin = As(await AdminTokenAsync());
        var page = await admin.GetFromJsonAsync<PagedResult<UserDto>>(
            $"/api/v1/users?search={Uri.EscapeDataString(email)}&pageSize=10", _json);
        Assert.DoesNotContain(page!.Items, u => u.Email == email);
    }

    [Fact]
    public async Task Register_AsARoleWithoutUsersWrite_Returns403()
    {
        var sales = As(await TokenForAsync("SalesAgent"));

        var response = await sales.PostAsJsonAsync("/api/v1/auth/register",
            new { email = $"sales-{Guid.NewGuid():N}@erp.local", password = "Password1", fullName = "Nope", phoneNumber = (string?)null });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Register_AsAdmin_Returns201WithNoSession()
    {
        var admin = As(await AdminTokenAsync());
        var email = $"staff-{Guid.NewGuid():N}@erp.local";

        var response = await admin.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password = "Password1", fullName = "New Staff", phoneNumber = (string?)null });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        // The body is an account, not a session: no access token, no refresh token.
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(_json);
        Assert.False(body.TryGetProperty("accessToken", out _));
        Assert.False(body.TryGetProperty("refreshToken", out _));
        Assert.Equal(email, body.GetProperty("email").GetString());
        Assert.Empty(body.GetProperty("roles").EnumerateArray());

        // And the account cannot sign in yet: no role means nothing to do.
        var login = await _anonymous.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "Password1" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = await login.Content.ReadFromJsonAsync<AuthResponse>(_json);
        Assert.Empty(session!.Roles);
        Assert.Empty(session.Permissions);
    }

    [Fact]
    public async Task Register_AsAdmin_WithAWeakPassword_Returns400WithFieldErrors()
    {
        var admin = As(await AdminTokenAsync());

        var response = await admin.PostAsJsonAsync("/api/v1/auth/register",
            new { email = $"weak-{Guid.NewGuid():N}@erp.local", password = "short", fullName = "Weak", phoneNumber = (string?)null });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ProblemAsync(response);
        Assert.Equal("validation_failed", CodeOf(problem));
        Assert.True(problem.TryGetProperty("errors", out var errors));
        Assert.True(errors.EnumerateObject().Any());
    }

    // ---- stock and approvals over HTTP ---------------------------------------------------------

    [Fact]
    public async Task StockAdjustment_WithinTheThreshold_Returns201AndMovesTheLevel()
    {
        var admin = As(await AdminTokenAsync());
        var context = await ContextAsync(admin);
        var productId = await NewProductAsync(admin);
        var keeper = As(await TokenForAsync("WarehouseKeeper"));

        Assert.Equal(HttpStatusCode.Created, (await AdjustAsync(keeper, productId, context.WarehouseId, 100, 0)).StatusCode);
        var response = await AdjustAsync(keeper, productId, context.WarehouseId, 15, 0);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var movement = await response.Content.ReadFromJsonAsync<StockMovementDto>(_json);
        Assert.Equal(15, movement!.Quantity);
        Assert.Equal("Receipt", movement.Type);
        Assert.Equal(115, await QuantityAsync(keeper, productId, context.WarehouseId));
    }

    [Fact]
    public async Task StockAdjustment_AboveTheThreshold_Returns202AndLeavesTheLevelAlone()
    {
        var admin = As(await AdminTokenAsync());
        var context = await ContextAsync(admin);
        var productId = await NewProductAsync(admin);
        var keeper = As(await TokenForAsync("WarehouseKeeper"));

        await AdjustAsync(keeper, productId, context.WarehouseId, 100, 0);
        var response = await AdjustAsync(keeper, productId, context.WarehouseId, -60, 3);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var approval = await response.Content.ReadFromJsonAsync<ApprovalDto>(_json);
        Assert.Equal("Pending", approval!.Status);
        Assert.Equal("stock.adjust", approval.Action);
        Assert.Equal(100, await QuantityAsync(keeper, productId, context.WarehouseId));
    }

    [Fact]
    public async Task Approval_ByADifferentUser_MovesTheStockAndCannotBeRepeated()
    {
        var admin = As(await AdminTokenAsync());
        var context = await ContextAsync(admin);
        var productId = await NewProductAsync(admin);
        var keeper = As(await TokenForAsync("WarehouseKeeper"));
        var manager = As(await TokenForAsync("BranchManager"));

        await AdjustAsync(keeper, productId, context.WarehouseId, 100, 0);
        var requested = await AdjustAsync(keeper, productId, context.WarehouseId, -60, 3);
        var approval = await requested.Content.ReadFromJsonAsync<ApprovalDto>(_json);

        var approved = await manager.PostAsJsonAsync($"/api/v1/approvals/{approval!.Id}/approve",
            new { comments = "checked the damage report" });

        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var decided = await approved.Content.ReadFromJsonAsync<ApprovalDto>(_json);
        Assert.Equal("Approved", decided!.Status);
        Assert.Equal(40, await QuantityAsync(keeper, productId, context.WarehouseId));

        var again = await manager.PostAsJsonAsync($"/api/v1/approvals/{approval.Id}/approve",
            new { comments = "again" });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(40, await QuantityAsync(keeper, productId, context.WarehouseId));
    }

    // ---- orders, payments and reports over HTTP -------------------------------------------------

    [Fact]
    public async Task Order_Confirm_IssuesStockAndDropsTheLevel()
    {
        var admin = As(await AdminTokenAsync());
        var context = await ContextAsync(admin);
        var productId = await NewProductAsync(admin, price: 45m);
        var keeper = As(await TokenForAsync("WarehouseKeeper"));
        var sales = As(await TokenForAsync("SalesAgent"));

        await AdjustAsync(keeper, productId, context.WarehouseId, 100, 0);
        var created = await CreateOrderAsync(sales, context, productId, 10);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var order = await created.Content.ReadFromJsonAsync<OrderDto>(_json);
        Assert.Equal(450m, order!.Total);
        Assert.StartsWith("ORD-", order.OrderNumber);

        var confirmed = await sales.PostAsync($"/api/v1/orders/{order.Id}/confirm", null);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);

        var after = await confirmed.Content.ReadFromJsonAsync<OrderDto>(_json);
        Assert.Equal("Confirmed", after!.Status);
        Assert.Equal(90, await QuantityAsync(keeper, productId, context.WarehouseId));
    }

    [Fact]
    public async Task Order_ConfirmBeyondStock_Returns409AndLeavesTheLevel()
    {
        var admin = As(await AdminTokenAsync());
        var context = await ContextAsync(admin);
        var productId = await NewProductAsync(admin);
        var keeper = As(await TokenForAsync("WarehouseKeeper"));
        var sales = As(await TokenForAsync("SalesAgent"));

        await AdjustAsync(keeper, productId, context.WarehouseId, 5, 0);
        var created = await CreateOrderAsync(sales, context, productId, 10);
        var order = await created.Content.ReadFromJsonAsync<OrderDto>(_json);

        var response = await sales.PostAsync($"/api/v1/orders/{order!.Id}/confirm", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ProblemAsync(response);
        Assert.Equal("insufficient_stock", CodeOf(problem));
        Assert.Equal(5, await QuantityAsync(keeper, productId, context.WarehouseId));
    }

    [Fact]
    public async Task Payments_PartialThenFinal_SettleTheOrderAndRefundsReopenIt()
    {
        var admin = As(await AdminTokenAsync());
        var context = await ContextAsync(admin);
        var productId = await NewProductAsync(admin, price: 100m);
        var keeper = As(await TokenForAsync("WarehouseKeeper"));
        var sales = As(await TokenForAsync("SalesAgent"));

        await AdjustAsync(keeper, productId, context.WarehouseId, 10, 0);
        var created = await CreateOrderAsync(sales, context, productId, 2);
        var order = await created.Content.ReadFromJsonAsync<OrderDto>(_json);
        await sales.PostAsync($"/api/v1/orders/{order!.Id}/confirm", null);

        var first = await sales.PostAsJsonAsync($"/api/v1/orders/{order.Id}/payments",
            new { amount = 80m, method = 0, reference = "receipt-1" });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await sales.PostAsJsonAsync($"/api/v1/orders/{order.Id}/payments",
            new { amount = 120m, method = 1, reference = "receipt-2" });
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);

        var settled = await admin.GetFromJsonAsync<OrderDto>($"/api/v1/orders/{order.Id}", _json);
        Assert.Equal("Paid", settled!.Status);
        Assert.Equal("Completed", settled.PaymentStatus);
        Assert.Equal(200m, settled.PaidAmount);

        var overpay = await sales.PostAsJsonAsync($"/api/v1/orders/{order.Id}/payments",
            new { amount = 1m, method = 0, reference = (string?)null });
        Assert.Equal(HttpStatusCode.Conflict, overpay.StatusCode);
        Assert.Equal("payment_exceeds_balance", CodeOf(await ProblemAsync(overpay)));

        var payment = await second.Content.ReadFromJsonAsync<PaymentDto>(_json);
        var refund = await sales.PostAsJsonAsync($"/api/v1/payments/{payment!.Id}/refund", new { });
        Assert.Equal(HttpStatusCode.OK, refund.StatusCode);

        var refunded = await refund.Content.ReadFromJsonAsync<PaymentDto>(_json);
        Assert.Equal("Refunded", refunded!.Status);

        var reopened = await admin.GetFromJsonAsync<OrderDto>($"/api/v1/orders/{order.Id}", _json);
        Assert.Equal("Pending", reopened!.PaymentStatus);
        Assert.Equal(80m, reopened.PaidAmount);
    }

    [Fact]
    public async Task Orders_ForASalesperson_ListOnlyTheirOwnAndTheCountMatches()
    {
        var admin = As(await AdminTokenAsync());
        var context = await ContextAsync(admin);
        var productId = await NewProductAsync(admin);
        var sales = As(await TokenForAsync("SalesAgent"));

        // One order the salesperson raises and one the administrator raises in the same branch, so a scope
        // that leaks would show the second one.
        var mine = await (await CreateOrderAsync(sales, context, productId, 1))
            .Content.ReadFromJsonAsync<OrderDto>(_json);
        var theirs = await (await CreateOrderAsync(admin, context, productId, 1))
            .Content.ReadFromJsonAsync<OrderDto>(_json);

        var list = await sales.GetFromJsonAsync<PagedResult<OrderDto>>("/api/v1/orders?pageSize=100", _json);

        Assert.NotNull(list);
        Assert.All(list!.Items, o => Assert.Equal(mine!.CreatedBy, o.CreatedBy));
        Assert.DoesNotContain(list.Items, o => o.Id == theirs!.Id);
        Assert.Equal(list.Items.Count, list.TotalCount);

        // Everyone else keeps the list they had, including the two read-only roles.
        var adminList = await admin.GetFromJsonAsync<PagedResult<OrderDto>>("/api/v1/orders?pageSize=100", _json);
        Assert.True(adminList!.TotalCount > list.TotalCount);
        Assert.Contains(theirs!.Id, adminList.Items.Select(o => o.Id));

        foreach (var role in new[] { "Accountant", "Auditor" })
        {
            var reader = As(await TokenForAsync(role));
            var readerList = await reader.GetFromJsonAsync<PagedResult<OrderDto>>("/api/v1/orders?pageSize=100", _json);
            Assert.Equal(adminList.TotalCount, readerList!.TotalCount);
            Assert.Contains(theirs.Id, readerList.Items.Select(o => o.Id));
        }
    }

    [Fact]
    public async Task Reports_SalesSummary_ReturnsLiveFigures()
    {
        var admin = As(await AdminTokenAsync());
        var context = await ContextAsync(admin);
        var productId = await NewProductAsync(admin, price: 300m);
        var keeper = As(await TokenForAsync("WarehouseKeeper"));
        var sales = As(await TokenForAsync("SalesAgent"));
        var accountant = As(await TokenForAsync("Accountant"));

        await AdjustAsync(keeper, productId, context.WarehouseId, 10, 0);
        var created = await CreateOrderAsync(sales, context, productId, 2);
        var order = await created.Content.ReadFromJsonAsync<OrderDto>(_json);
        await sales.PostAsync($"/api/v1/orders/{order!.Id}/confirm", null);

        // The report measures its business day in Reports:TimeZoneId (Africa/Cairo), not UTC. Taking "today"
        // from UTC made this test fail between 22:00 and 24:00 UTC, when Cairo is already on the next day.
        var reportZone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, reportZone))
            .ToString("yyyy-MM-dd");
        var response = await accountant.GetAsync($"/api/v1/reports/sales-summary?from={today}&to={today}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Over the wire the dashboard must receive two separately named figures, not one number called
        // "revenue". The exact values are pinned by the service tests on an isolated database; this test
        // pins the contract the dashboard reads.
        var summary = await response.Content.ReadFromJsonAsync<JsonElement>(_json);
        Assert.True(summary.TryGetProperty("invoicedAmount", out var invoiced));
        Assert.True(summary.TryGetProperty("collectedAmount", out var collected));
        Assert.Equal(JsonValueKind.Number, invoiced.ValueKind);
        Assert.Equal(JsonValueKind.Number, collected.ValueKind);
        Assert.True(invoiced.GetDecimal() >= 600m);
        Assert.True(summary.GetProperty("orderCount").GetInt32() >= 1);
        Assert.Contains(summary.GetProperty("byBranch").EnumerateArray(),
            b => b.GetProperty("branchId").GetGuid() == context.BranchId);
    }

    [Fact]
    public async Task Reports_WithAnInvertedRange_Return400WithFieldErrors()
    {
        var accountant = As(await TokenForAsync("Accountant"));

        var response = await accountant.GetAsync("/api/v1/reports/sales-summary?from=2026-12-20&to=2026-12-19");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ProblemAsync(response);
        Assert.Equal("validation_failed", CodeOf(problem));
        Assert.True(problem.TryGetProperty("errors", out _));
    }

    [Fact]
    public async Task AuditLog_RequiresThePermissionAndRecordsStockChanges()
    {
        var admin = As(await AdminTokenAsync());
        var context = await ContextAsync(admin);
        var productId = await NewProductAsync(admin);
        await AdjustAsync(admin, productId, context.WarehouseId, 40, 0);
        await AdjustAsync(admin, productId, context.WarehouseId, 5, 0);

        var auditor = As(await TokenForAsync("Auditor"));
        var logs = await auditor.GetFromJsonAsync<PagedResult<AuditLogDto>>(
            "/api/v1/audit-logs?entityName=StockItem&pageSize=10", _json);

        Assert.NotNull(logs);
        Assert.True(logs!.TotalCount > 0);
        Assert.All(logs.Items, l => Assert.Equal("StockItem", l.EntityName));

        var keeper = As(await TokenForAsync("WarehouseKeeper"));
        var forbidden = await keeper.GetAsync("/api/v1/audit-logs");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }
}

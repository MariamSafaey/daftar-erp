using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Application.Common.Models;
using Erp.Application.DTOs.Auth;
using Erp.Application.DTOs.Catalog;
using Erp.Application.DTOs.Organization;
using Erp.Application.DTOs.Sales;
using Xunit;

namespace Erp.UnitTests.Api;

/// <summary>
/// The order edit and delete endpoints as the interface will call them: a real HTTP request through the real
/// pipeline - JWT, the permission policy, the exception middleware - so what is asserted is the status, the
/// code and the Arabic sentence the screen shows, not an exception type inside the process.
/// </summary>
public class OrderEditDeleteEndpointTests
{
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private sealed class Session : IDisposable
    {
        private readonly ErpApiFactory _factory;

        public Session()
        {
            _factory = new ErpApiFactory();
            _factory.EnsureSeeded();
        }

        public Guid ManagerBranchId => _factory.ManagerBranchId;

        public async Task<HttpClient> LoginAsync(string email, string password)
        {
            var client = _factory.CreateClient();
            var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
            var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
            return client;
        }

        public Task<HttpClient> AdminAsync() => LoginAsync(ErpApiFactory.AdminEmail, ErpApiFactory.AdminPassword);

        public Task<HttpClient> SalesAsync() => LoginAsync("sales@erp.local", "Sales123!");

        public Task<HttpClient> OtherSalesAsync() => LoginAsync("sales2@erp.local", "Sales234!");

        public Task<HttpClient> ManagerAsync() => LoginAsync("manager@erp.local", "Manager123!");

        public void Dispose() => _factory.Dispose();
    }

    private async Task<(Guid CustomerId, Guid BranchId, Guid WarehouseId, Guid ProductId)> DraftInputsAsync(HttpClient client)
    {
        var customers = await client.GetFromJsonAsync<PagedResult<CustomerDto>>("/api/v1/customers?pageSize=50", _json);
        var warehouses = await client.GetFromJsonAsync<PagedResult<WarehouseDto>>("/api/v1/warehouses?pageSize=50", _json);
        var products = await client.GetFromJsonAsync<PagedResult<ProductDto>>("/api/v1/products?pageSize=50", _json);

        var warehouse = warehouses!.Items.First();

        // The cheapest product, so an order stays inside the salesperson's ceiling and the test is about the
        // edit path rather than about an escalation to a manager.
        var product = products!.Items.OrderBy(p => p.UnitPrice).First();

        return (customers!.Items.First().Id, warehouse.BranchId, warehouse.Id, product.Id);
    }

    private async Task<OrderDto> CreateOrderAsync(HttpClient client, int quantity = 2)
    {
        var inputs = await DraftInputsAsync(client);

        var response = await client.PostAsJsonAsync("/api/v1/orders", new
        {
            customerId = inputs.CustomerId,
            branchId = inputs.BranchId,
            warehouseId = inputs.WarehouseId,
            items = new[] { new { productId = inputs.ProductId, quantity, unitPrice = (decimal?)null } },
            discount = (decimal?)null,
            tax = (decimal?)null,
            notes = "first pass"
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<OrderDto>(_json))!;
    }

    private static object EditBody(
        Guid customerId, Guid branchId, Guid warehouseId, Guid productId, int quantity, decimal? discount = null) =>
        new
        {
            customerId,
            branchId,
            warehouseId,
            items = new[] { new { id = (Guid?)null, productId, quantity, unitPrice = (decimal?)null } },
            discount,
            tax = (decimal?)null,
            notes = "edited"
        };

    [Fact]
    public async Task ASalesperson_EditsTheirOwnDraftOverHttp()
    {
        using var session = new Session();
        var sales = await session.SalesAsync();

        var order = await CreateOrderAsync(sales, quantity: 2);
        var inputs = await DraftInputsAsync(sales);

        var response = await sales.PutAsJsonAsync($"/api/v1/orders/{order.Id}",
            EditBody(inputs.CustomerId, inputs.BranchId, inputs.WarehouseId, inputs.ProductId, quantity: 5));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var edited = await response.Content.ReadFromJsonAsync<OrderDto>(_json);
        Assert.Equal(5, edited!.Items.Single().Quantity);
        Assert.Equal("edited", edited.Notes);

        // And the change is in the audit trail the audit screen reads, with the fields named as it translates them.
        var admin = await session.AdminAsync();
        var audit = await admin.GetFromJsonAsync<PagedResult<AuditStub>>(
            $"/api/v1/audit-logs?entityName=Order&entityId={order.Id}&pageSize=5", _json);

        var row = audit!.Items.First();
        Assert.Equal("Update", row.Action);
        Assert.Contains(row.Changes!, change => change.Field == "subTotal");
    }

    [Fact]
    public async Task DeletingADraft_AnswersNoContentAndTheOrderIsGone()
    {
        using var session = new Session();
        var sales = await session.SalesAsync();

        var order = await CreateOrderAsync(sales);

        var response = await sales.DeleteAsync($"/api/v1/orders/{order.Id}");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var after = await sales.GetAsync($"/api/v1/orders/{order.Id}");
        Assert.Equal(HttpStatusCode.NotFound, after.StatusCode);
    }

    [Fact]
    public async Task AnotherSalespersonsOrder_IsRefusedInArabicWithItsOwnCode()
    {
        using var session = new Session();
        var sales = await session.SalesAsync();
        var other = await session.OtherSalesAsync();

        var order = await CreateOrderAsync(sales);
        var inputs = await DraftInputsAsync(other);

        var response = await other.PutAsJsonAsync($"/api/v1/orders/{order.Id}",
            EditBody(inputs.CustomerId, inputs.BranchId, inputs.WarehouseId, inputs.ProductId, quantity: 1));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(_json);
        Assert.Equal("order_not_owned", problem.GetProperty("code").GetString());
        Assert.Contains("لا يمكنك تعديل طلب لا يخصك", problem.GetProperty("detail").GetString());

        var delete = await other.DeleteAsync($"/api/v1/orders/{order.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
    }

    [Fact]
    public async Task AConfirmedOrder_IsRefusedAndTheRefusalPointsAtCancel()
    {
        using var session = new Session();
        var sales = await session.SalesAsync();

        var order = await CreateOrderAsync(sales, quantity: 1);
        var confirmed = await sales.PostAsync($"/api/v1/orders/{order.Id}/confirm", null);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);

        var inputs = await DraftInputsAsync(sales);

        var edit = await sales.PutAsJsonAsync($"/api/v1/orders/{order.Id}",
            EditBody(inputs.CustomerId, inputs.BranchId, inputs.WarehouseId, inputs.ProductId, quantity: 3));
        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);

        var editProblem = await edit.Content.ReadFromJsonAsync<JsonElement>(_json);
        Assert.Equal("order_not_editable", editProblem.GetProperty("code").GetString());
        Assert.Contains("الإلغاء أو الإرجاع", editProblem.GetProperty("detail").GetString());

        var delete = await sales.DeleteAsync($"/api/v1/orders/{order.Id}");
        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);

        var deleteProblem = await delete.Content.ReadFromJsonAsync<JsonElement>(_json);
        Assert.Equal("order_not_deletable", deleteProblem.GetProperty("code").GetString());
        Assert.Contains("استخدم الإلغاء", deleteProblem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task ABranchManager_EditsAnOrderInTheirBranchAndIsRefusedAnotherBranchs()
    {
        using var session = new Session();
        var sales = await session.SalesAsync();
        var manager = await session.ManagerAsync();

        var warehouses = await sales.GetFromJsonAsync<PagedResult<WarehouseDto>>("/api/v1/warehouses?pageSize=50", _json);
        var own = warehouses!.Items.First(w => w.BranchId == session.ManagerBranchId);
        var foreign = warehouses.Items.First(w => w.BranchId != session.ManagerBranchId);

        var customers = await sales.GetFromJsonAsync<PagedResult<CustomerDto>>("/api/v1/customers?pageSize=50", _json);
        var products = await sales.GetFromJsonAsync<PagedResult<ProductDto>>("/api/v1/products?pageSize=50", _json);
        var customerId = customers!.Items.First().Id;
        var productId = products!.Items.OrderBy(p => p.UnitPrice).First().Id;

        async Task<OrderDto> RaiseAsync(Guid branchId, Guid warehouseId)
        {
            var created = await sales.PostAsJsonAsync("/api/v1/orders", new
            {
                customerId, branchId, warehouseId,
                items = new[] { new { productId, quantity = 2, unitPrice = (decimal?)null } },
                discount = (decimal?)null, tax = (decimal?)null, notes = (string?)null
            });

            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            return (await created.Content.ReadFromJsonAsync<OrderDto>(_json))!;
        }

        var ownBranchOrder = await RaiseAsync(own.BranchId, own.Id);
        var foreignBranchOrder = await RaiseAsync(foreign.BranchId, foreign.Id);

        var allowed = await manager.PutAsJsonAsync($"/api/v1/orders/{ownBranchOrder.Id}",
            EditBody(customerId, own.BranchId, own.Id, productId, quantity: 4));
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);

        var refused = await manager.PutAsJsonAsync($"/api/v1/orders/{foreignBranchOrder.Id}",
            EditBody(customerId, foreign.BranchId, foreign.Id, productId, quantity: 4));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>(_json);
        Assert.Equal("order_out_of_branch", problem.GetProperty("code").GetString());
        Assert.Contains("فرع آخر", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task AUserWithoutOrdersWrite_CannotReachTheEditOrDeleteRoutesAtAll()
    {
        using var session = new Session();
        var sales = await session.SalesAsync();
        var order = await CreateOrderAsync(sales);

        var keeper = await session.LoginAsync("keeper@erp.local", "Keeper123!");
        var inputs = await DraftInputsAsync(keeper);

        var edit = await keeper.PutAsJsonAsync($"/api/v1/orders/{order.Id}",
            EditBody(inputs.CustomerId, inputs.BranchId, inputs.WarehouseId, inputs.ProductId, quantity: 1));

        Assert.Equal(HttpStatusCode.Forbidden, edit.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await keeper.DeleteAsync($"/api/v1/orders/{order.Id}")).StatusCode);
    }

    private sealed record AuditStub(
        Guid Id, Guid? UserId, string Action, string EntityName, string? EntityId,
        string? OldValuesJson, string? NewValuesJson, string? IpAddress, string? TraceId, DateTime Timestamp,
        IReadOnlyList<AuditChangeStub>? Changes);

    private sealed record AuditChangeStub(string Field, string? OldValue, string? NewValue);
}

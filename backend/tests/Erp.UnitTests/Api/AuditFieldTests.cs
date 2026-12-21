using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Erp.Application.Common.Models;
using Erp.Application.DTOs.Auth;
using Erp.Application.DTOs.Catalog;
using Erp.Application.DTOs.Governance;
using Erp.Application.DTOs.Organization;
using Xunit;

namespace Erp.UnitTests.Api;

/// <summary>
/// Audit rows carry stable field keys and a translatable catalogue, so an Arabic screen never has to print a
/// property name. A key is a key (lastLoginAtUtc), not a sentence, and the English label is a fallback the
/// interface replaces with its own translation.
/// </summary>
public class AuditFieldTests
{
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private static async Task<(ErpApiFactory Factory, HttpClient Admin, HttpClient As)> StartAsync(
        string role, JsonSerializerOptions json)
    {
        var factory = new ErpApiFactory();
        factory.EnsureSeeded();

        var admin = factory.CreateClient();
        var adminLogin = await admin.PostAsJsonAsync("/api/v1/auth/login",
            new { email = ErpApiFactory.AdminEmail, password = ErpApiFactory.AdminPassword });
        var adminAuth = await adminLogin.Content.ReadFromJsonAsync<AuthResponse>(json);
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth!.AccessToken);

        var client = factory.CreateClient();
        var user = ErpApiFactory.Users.First(u => u.Role == role);
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = user.Email, password = user.Password });
        var auth = await login.Content.ReadFromJsonAsync<AuthResponse>(json);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);

        return (factory, admin, client);
    }

    private static readonly Regex KeyShape = new("^[a-z][A-Za-z0-9]*$");

    [Fact]
    public async Task TheFieldCatalogue_ListsEveryAuditedFieldWithAStableKey()
    {
        var (factory, _, auditor) = await StartAsync("Auditor", _json);
        using var _f = factory;

        var catalogue = await auditor.GetFromJsonAsync<List<AuditEntityFieldsDto>>("/api/v1/audit-logs/fields", _json);

        Assert.NotNull(catalogue);
        Assert.NotEmpty(catalogue!);

        // Every key is a translatable token, never a humanised sentence with spaces.
        Assert.All(catalogue, entity => Assert.All(entity.Fields, field => Assert.Matches(KeyShape, field.Key)));

        var user = catalogue.Single(e => e.Entity == "User");
        var lastLogin = user.Fields.Single(f => f.Key == "lastLoginAtUtc");
        Assert.Equal("Last login at UTC", lastLogin.Label);

        var stock = catalogue.Single(e => e.Entity == "StockItem");
        Assert.Contains(stock.Fields, f => f.Key == "quantity");
        Assert.Equal("Quantity", stock.Fields.Single(f => f.Key == "quantity").Label);

        // Secrets never appear, even as a key with no value.
        var everyKey = catalogue.SelectMany(e => e.Fields.Select(f => f.Key)).ToList();
        Assert.DoesNotContain("passwordHash", everyKey);
        Assert.DoesNotContain("securityStamp", everyKey);
        Assert.DoesNotContain("tokenHash", everyKey);
    }

    [Fact]
    public async Task AnAuditRow_CarriesFieldKeysAndValuesInsteadOfRawNames()
    {
        var (factory, admin, auditor) = await StartAsync("Auditor", _json);
        using var _f = factory;

        var warehouses = await admin.GetFromJsonAsync<PagedResult<WarehouseDto>>("/api/v1/warehouses?pageSize=50", _json);
        var warehouse = warehouses!.Items.First(w => w.Code == "CAI-W1");
        var categories = await admin.GetFromJsonAsync<List<CategoryDto>>("/api/v1/categories", _json);

        var product = await admin.PostAsJsonAsync("/api/v1/products", new
        {
            sku = $"AUD-{Guid.NewGuid():N}"[..12],
            name = "Audited product",
            description = (string?)null,
            categoryId = categories!.First().Id,
            unitPrice = 100m,
            costPrice = 50m,
            reorderLevel = 0
        });
        var productId = (await product.Content.ReadFromJsonAsync<ProductDto>(_json))!.Id;

        // First receipt creates the stock row, the second is an update the audit trail records.
        // Both receipts stay under the 50-unit approval threshold, and the pair is distinctive enough that
        // this test finds its own audit row rather than another test's.
        foreach (var step in new[] { 47, 3 })
        {
            var adjusted = await admin.PostAsJsonAsync("/api/v1/stock/adjustments", new
            {
                productId, warehouseId = warehouse.Id, quantity = step, type = 0,
                reference = (string?)null, notes = "audit test"
            });
            Assert.Equal(HttpStatusCode.Created, adjusted.StatusCode);
        }

        var page = await auditor.GetFromJsonAsync<PagedResult<AuditLogDto>>(
            "/api/v1/audit-logs?entityName=StockItem&action=Update&pageSize=100", _json);

        Assert.NotNull(page);
        var updated = page!.Items.First(l =>
            l.Changes is not null &&
            l.Changes.Any(c => c.Field == "quantity" && c.OldValue == "47" && c.NewValue == "50"));

        Assert.All(updated.Changes!, change => Assert.Matches(KeyShape, change.Field));

        // The raw JSON is still there for anything that already parses it.
        Assert.False(string.IsNullOrWhiteSpace(updated.NewValuesJson));
    }

    [Fact]
    public async Task TheFieldCatalogue_RequiresTheAuditPermission()
    {
        var (factory, _, sales) = await StartAsync("SalesAgent", _json);
        using var _f = factory;

        var response = await sales.GetAsync("/api/v1/audit-logs/fields");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}

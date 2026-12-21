using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Erp.Application.DTOs.Auth;
using Erp.Application.DTOs.Reports;
using Xunit;

namespace Erp.UnitTests.Api;

/// <summary>
/// The consolidated export over HTTP: one download, the summary sheet first, the sections labelled in
/// Arabic, and the single-table files still there beside it.
/// </summary>
public class ReportExportEndpointTests
{
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private static async Task<HttpClient> AsAdminAsync(JsonSerializerOptions json)
    {
        var factory = new ErpApiFactory();
        factory.EnsureSeeded();
        var client = factory.CreateClient();

        var login = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = ErpApiFactory.AdminEmail, password = ErpApiFactory.AdminPassword });
        var auth = await login.Content.ReadFromJsonAsync<AuthResponse>(json);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    private static async Task<HttpClient> AsRoleAsync(string role, JsonSerializerOptions json)
    {
        var factory = new ErpApiFactory();
        factory.EnsureSeeded();
        var client = factory.CreateClient();

        var user = ErpApiFactory.Users.First(u => u.Role == role);
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = user.Email, password = user.Password });
        var auth = await login.Content.ReadFromJsonAsync<AuthResponse>(json);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    [Fact]
    public async Task OneDownload_ReturnsAWorkbookWithTheSummarySheetFirst()
    {
        var client = await AsAdminAsync(_json);

        var response = await client.GetAsync("/api/v1/reports/export?from=2026-12-01&to=2026-12-20");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            response.Content.Headers.ContentType!.MediaType);

        var fileName = response.Content.Headers.ContentDisposition!.FileName!.Trim('"');
        Assert.Equal("erp-reports-2026-12-20.xlsx", fileName);

        var bytes = await response.Content.ReadAsByteArrayAsync();

        // A real zip, with the sheet names in Arabic and the summary first.
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        Assert.Contains(zip.Entries, entry => entry.FullName == "xl/workbook.xml");

        using var reader = new StreamReader(zip.GetEntry("xl/workbook.xml")!.Open(), Encoding.UTF8);
        var workbook = await reader.ReadToEndAsync();

        var summaryIndex = workbook.IndexOf("الملخص", StringComparison.Ordinal);
        var branchIndex = workbook.IndexOf("المبيعات حسب الفرع", StringComparison.Ordinal);
        var lowStockIndex = workbook.IndexOf("النواقص", StringComparison.Ordinal);

        Assert.True(summaryIndex > 0);
        Assert.True(branchIndex > summaryIndex);
        Assert.True(lowStockIndex > branchIndex);
    }

    [Fact]
    public async Task TheSectionsAreListedSoTheButtonCanSayWhatItContains()
    {
        var client = await AsAdminAsync(_json);

        var sections = await client.GetFromJsonAsync<IReadOnlyList<ReportSectionDto>>(
            "/api/v1/reports/export/sections", _json);

        Assert.Equal(new[] { "sales-summary", "branch-sales", "low-stock" },
            sections!.Select(section => section.Code).ToArray());
        Assert.Equal("النواقص", sections[2].TitleAr);
    }

    [Fact]
    public async Task ASingleTable_IsStillAvailableAsCsv()
    {
        var client = await AsAdminAsync(_json);

        var response = await client.GetAsync("/api/v1/reports/export/branch-sales?format=csv&from=2026-12-01&to=2026-12-20");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);

        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        Assert.Contains("الفرع", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public async Task AnUnknownSection_IsRefusedWithTheListOfRealOnes()
    {
        var client = await AsAdminAsync(_json);

        var response = await client.GetAsync("/api/v1/reports/export/profit-and-loss");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(_json);
        var errors = problem.GetProperty("errors").GetProperty("section")[0].GetString();
        Assert.Contains("low-stock", errors);
    }

    [Theory]
    [InlineData("SalesAgent")]
    [InlineData("WarehouseKeeper")]
    public async Task RolesWithoutReportsRead_CannotExport(string role)
    {
        var client = await AsRoleAsync(role, _json);

        var response = await client.GetAsync("/api/v1/reports/export");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ABranchManager_ExportsTheWholeFileToo()
    {
        var client = await AsRoleAsync("BranchManager", _json);

        var response = await client.GetAsync("/api/v1/reports/export");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}

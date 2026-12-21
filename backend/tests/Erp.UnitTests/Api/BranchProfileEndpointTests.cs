using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Application.Common.Models;
using Erp.Application.DTOs.Auth;
using Erp.Application.DTOs.Organization;
using Xunit;

namespace Erp.UnitTests.Api;

/// <summary>
/// The branch profile the map reads: address, phone, working hours, manager and coordinates, added to the
/// branches endpoint beside the aggregates it already returned. A branch that is not placed yet is drawn as
/// unplaced, never at 0,0, and only an administrator may change any of it.
/// </summary>
public class BranchProfileEndpointTests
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
        var login = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = user.Email, password = user.Password });
        var auth = await login.Content.ReadFromJsonAsync<AuthResponse>(json);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    [Fact]
    public async Task TheBranchesEndpoint_CarriesAProfileWithCoordinatesAndTheAggregatesItAlreadyHad()
    {
        var client = await AsAdminAsync(_json);

        var branches = await client.GetFromJsonAsync<PagedResult<BranchDto>>("/api/v1/branches?pageSize=50", _json);

        var cairo = branches!.Items.First(b => b.Code == "CAI");

        Assert.NotNull(cairo.Profile);
        Assert.True(cairo.Profile!.HasCoordinates);
        Assert.Equal(30.0444, cairo.Profile.Latitude!.Value, 4);
        Assert.Equal(31.2357, cairo.Profile.Longitude!.Value, 4);
        Assert.False(string.IsNullOrWhiteSpace(cairo.Profile.WorkingHours));
        Assert.Equal("Omar Fathy", cairo.Profile.ManagerName);

        // The aggregates the screen already showed are still there, beside the profile.
        Assert.True(cairo.WarehouseCount >= 1);
        Assert.True(cairo.EmployeeCount >= 1);
    }

    [Fact]
    public async Task AnAdministrator_EditsTheProfileAndTheChangeIsAudited()
    {
        var client = await AsAdminAsync(_json);
        var branches = await client.GetFromJsonAsync<PagedResult<BranchDto>>("/api/v1/branches?pageSize=50", _json);
        var alex = branches!.Items.First(b => b.Code == "ALX");

        var response = await client.PutAsJsonAsync($"/api/v1/branches/{alex.Id}", new
        {
            name = alex.Name,
            address = "9 El Geish Road, Alexandria",
            phone = "+20 3 5555 0000",
            isActive = true,
            workingHours = "Sat-Thu 10:00-20:00",
            managerName = "Hoda Kamal",
            latitude = 31.2156,
            longitude = 29.9553
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var updated = await response.Content.ReadFromJsonAsync<BranchDto>(_json);
        Assert.Equal("Hoda Kamal", updated!.Profile!.ManagerName);
        Assert.Equal("Sat-Thu 10:00-20:00", updated.Profile.WorkingHours);
        Assert.Equal(31.2156, updated.Profile.Latitude!.Value, 4);

        var audit = await client.GetFromJsonAsync<PagedResult<AuditLogDtoStub>>(
            $"/api/v1/audit-logs?entityName=Branch&entityId={alex.Id}&pageSize=10", _json);

        var row = audit!.Items.First();
        Assert.Equal("Update", row.Action);
        var changed = row.Changes!.Select(c => c.Field).ToList();
        Assert.Contains("managerName", changed);
        Assert.Contains("latitude", changed);
    }

    [Theory]
    // 0,0 is the middle of the Atlantic and is what an empty form sends.
    [InlineData(0d, 0d, "branch_coordinates_origin")]
    // Half a pair.
    [InlineData(30.1, null, "branch_coordinates_incomplete")]
    [InlineData(null, 31.2, "branch_coordinates_incomplete")]
    // Out of range.
    [InlineData(91d, 31.2, "branch_latitude_out_of_range")]
    [InlineData(30.1, 181d, "branch_longitude_out_of_range")]
    public async Task CoordinatesMustBeAValidPairOrAbsent(double? latitude, double? longitude, string expectedCode)
    {
        var client = await AsAdminAsync(_json);
        var branches = await client.GetFromJsonAsync<PagedResult<BranchDto>>("/api/v1/branches?pageSize=50", _json);
        var branch = branches!.Items.First();

        var response = await client.PutAsJsonAsync($"/api/v1/branches/{branch.Id}", new
        {
            name = branch.Name,
            address = branch.Address,
            phone = branch.Phone,
            isActive = true,
            latitude,
            longitude
        });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(_json);
        Assert.Equal(expectedCode, problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task WorkingHoursAreFreeTextButBounded()
    {
        var client = await AsAdminAsync(_json);
        var branches = await client.GetFromJsonAsync<PagedResult<BranchDto>>("/api/v1/branches?pageSize=50", _json);
        var branch = branches!.Items.First();

        var response = await client.PutAsJsonAsync($"/api/v1/branches/{branch.Id}", new
        {
            name = branch.Name,
            address = branch.Address,
            phone = branch.Phone,
            isActive = true,
            workingHours = new string('س', 200),
            managerName = (string?)null,
            latitude = (double?)null,
            longitude = (double?)null
        });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(_json);
        Assert.Equal("branch_profile_text_too_long", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task ABranchManager_CannotEditABranchProfile()
    {
        var client = await AsRoleAsync("BranchManager", _json);
        var branches = await client.GetFromJsonAsync<PagedResult<BranchDto>>("/api/v1/branches?pageSize=50", _json);
        var branch = branches!.Items.First();

        var response = await client.PutAsJsonAsync($"/api/v1/branches/{branch.Id}", new
        {
            name = branch.Name, address = "somewhere else", phone = (string?)null, isActive = true
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    /// <summary>The audit page's shape, only as much of it as this test reads.</summary>
    private sealed record AuditLogDtoStub(
        Guid Id, Guid? UserId, string Action, string EntityName, string? EntityId,
        string? OldValuesJson, string? NewValuesJson, string? IpAddress, string? TraceId, DateTime Timestamp,
        IReadOnlyList<AuditChangeDtoStub>? Changes);

    private sealed record AuditChangeDtoStub(string Field, string? OldValue, string? NewValue);
}

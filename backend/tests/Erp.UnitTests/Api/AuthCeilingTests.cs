using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.Application.DTOs.Auth;
using Xunit;

namespace Erp.UnitTests.Api;

/// <summary>
/// The caller's own ceiling on the auth payload, over the real API host: a salesperson or a branch manager
/// can read their own limits with nothing but a signed-in session, and an administrator sees no ceiling
/// because they have none.
/// </summary>
public class AuthCeilingTests
{
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private async Task<AuthResponse> LoginAsync(HttpClient client, string email, string password)
    {
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(_json);
        Assert.NotNull(auth);
        return auth!;
    }

    private static async Task<string> TokenForAsync(HttpClient client, string role, JsonSerializerOptions json)
    {
        var user = ErpApiFactory.Users.First(u => u.Role == role);
        var response = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = user.Email, password = user.Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<AuthResponse>(json))!.AccessToken;
    }

    [Theory]
    [InlineData("SalesAgent", 5, 5000, 10)]
    [InlineData("BranchManager", 15, 50000, 20)]
    public async Task SigningIn_ReturnsTheCallersOwnCeiling(string role, double discount, double total, int level)
    {
        using var factory = new ErpApiFactory();
        factory.EnsureSeeded();
        var client = factory.CreateClient();

        var user = ErpApiFactory.Users.First(u => u.Role == role);
        var auth = await LoginAsync(client, user.Email, user.Password);

        Assert.NotNull(auth.ApprovalCeiling);
        Assert.Equal((decimal)discount, auth.ApprovalCeiling!.MaxDiscountPercent);
        Assert.Equal((decimal)total, auth.ApprovalCeiling.MaxOrderTotal);
        Assert.Equal(level, auth.ApprovalCeiling.ApprovalLevel);
        Assert.Equal(role, auth.ApprovalCeiling.RoleName);
    }

    [Fact]
    public async Task SigningInAsAnAdministrator_ReturnsNoCeiling()
    {
        using var factory = new ErpApiFactory();
        factory.EnsureSeeded();
        var client = factory.CreateClient();

        var auth = await LoginAsync(client, ErpApiFactory.AdminEmail, ErpApiFactory.AdminPassword);

        // The seeded administrator is a SuperAdmin: unlimited, so there is no ceiling to show.
        Assert.Null(auth.ApprovalCeiling);
    }

    [Fact]
    public async Task Me_ReturnsTheSameCeilingWithoutAnyExtraPermission()
    {
        using var factory = new ErpApiFactory();
        factory.EnsureSeeded();

        // A salesperson holds no roles.read permission at all.
        var token = await TokenForAsync(factory.CreateClient(), "SalesAgent", _json);
        var sales = factory.CreateClient();
        sales.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var forbidden = await sales.GetAsync("/api/v1/roles");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var me = await sales.GetFromJsonAsync<Erp.Application.DTOs.Users.UserDto>("/api/v1/auth/me", _json);

        Assert.NotNull(me);
        Assert.NotNull(me!.ApprovalCeiling);
        Assert.Equal(5m, me.ApprovalCeiling!.MaxDiscountPercent);
        Assert.Equal(5000m, me.ApprovalCeiling.MaxOrderTotal);
        Assert.Equal(10, me.ApprovalCeiling.ApprovalLevel);
    }

    [Fact]
    public async Task AUserWithNoRole_HasNoCeilingToShow()
    {
        using var factory = new ErpApiFactory();
        factory.EnsureSeeded();

        var admin = factory.CreateClient();
        var adminAuth = await LoginAsync(admin, ErpApiFactory.AdminEmail, ErpApiFactory.AdminPassword);
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        var email = $"no-role-{Guid.NewGuid():N}@erp.local";
        var created = await admin.PostAsJsonAsync("/api/v1/auth/register",
            new { email, password = "Password1", fullName = "No Role", phoneNumber = (string?)null });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var auth = await LoginAsync(factory.CreateClient(), email, "Password1");

        Assert.Empty(auth.Roles);
        Assert.Null(auth.ApprovalCeiling);
    }

    [Fact]
    public async Task RefreshingASession_KeepsTheCeiling()
    {
        using var factory = new ErpApiFactory();
        factory.EnsureSeeded();
        var client = factory.CreateClient();

        var user = ErpApiFactory.Users.First(u => u.Role == "BranchManager");
        var auth = await LoginAsync(client, user.Email, user.Password);

        var refreshed = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = auth.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);

        var next = await refreshed.Content.ReadFromJsonAsync<AuthResponse>(_json);
        Assert.Equal(15m, next!.ApprovalCeiling!.MaxDiscountPercent);
        Assert.Equal(50000m, next.ApprovalCeiling.MaxOrderTotal);
        Assert.Equal(20, next.ApprovalCeiling.ApprovalLevel);
    }

    [Fact]
    public async Task EditingTheCeiling_ChangesWhatTheNextSignInShows()
    {
        using var factory = new ErpApiFactory();
        factory.EnsureSeeded();

        var admin = factory.CreateClient();
        var adminAuth = await LoginAsync(admin, ErpApiFactory.AdminEmail, ErpApiFactory.AdminPassword);
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.AccessToken);

        var roles = await admin.GetFromJsonAsync<List<Erp.Application.DTOs.Roles.RoleDto>>("/api/v1/roles", _json);
        var salesRole = roles!.Single(r => r.Name == "SalesAgent");

        try
        {
            var updated = await admin.PutAsJsonAsync($"/api/v1/roles/{salesRole.Id}/ceiling", new
            {
                maxDiscountPercent = 8m,
                maxOrderTotal = 8000m,
                approvalLevel = 10
            });
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

            var user = ErpApiFactory.Users.First(u => u.Role == "SalesAgent");
            var auth = await LoginAsync(factory.CreateClient(), user.Email, user.Password);

            Assert.Equal(8m, auth.ApprovalCeiling!.MaxDiscountPercent);
            Assert.Equal(8000m, auth.ApprovalCeiling.MaxOrderTotal);
        }
        finally
        {
            await admin.PutAsJsonAsync($"/api/v1/roles/{salesRole.Id}/ceiling", new
            {
                maxDiscountPercent = 5m,
                maxOrderTotal = 5000m,
                approvalLevel = 10
            });
        }
    }
}

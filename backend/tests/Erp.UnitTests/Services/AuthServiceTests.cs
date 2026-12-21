using Erp.Application.Common.Options;
using Erp.Application.DTOs.Auth;
using Erp.Application.Services;
using Erp.Domain.Entities;
using Erp.Domain.Exceptions;
using Erp.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Erp.UnitTests.Services;

public class AuthServiceTests
{
    private static AuthService Build(TestDb db)
    {
        var hasher = new PasswordHasher();
        var tokens = new JwtTokenService(Options.Create(TestOptions.Jwt), db.Clock);
        return new AuthService(db.Uow, hasher, tokens, db.CurrentUser, new FakeBus(),
            Options.Create(TestOptions.Security), Options.Create(TestOptions.Jwt), db.Clock,
            NullLogger<AuthService>.Instance);
    }

    [Fact]
    public async Task Login_WithValidCredentials_ReturnsTokensAndRoles()
    {
        using var db = new TestDb();
        await db.SeedUserAsync("admin@test.local", "Password1", "SuperAdmin");
        var service = Build(db);

        var response = await service.LoginAsync(new LoginRequest("admin@test.local", "Password1"));

        Assert.False(string.IsNullOrWhiteSpace(response.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(response.RefreshToken));
        Assert.Contains("SuperAdmin", response.Roles);
        Assert.Equal(1, await db.Context.RefreshTokens.CountAsync());
    }

    [Fact]
    public async Task Login_WithWrongPassword_ThrowsUnauthorized()
    {
        using var db = new TestDb();
        await db.SeedUserAsync("user@test.local", "Password1");
        var service = Build(db);

        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            service.LoginAsync(new LoginRequest("user@test.local", "wrong")));

        var user = await db.Context.Users.FirstAsync();
        Assert.Equal(1, user.AccessFailedCount);
    }

    [Fact]
    public async Task Login_FiveFailures_LocksTheAccount()
    {
        using var db = new TestDb();
        await db.SeedUserAsync("lock@test.local", "Password1");
        var service = Build(db);

        for (var i = 0; i < 4; i++)
            await Assert.ThrowsAsync<UnauthorizedException>(() => service.LoginAsync(new LoginRequest("lock@test.local", "bad")));

        // The fifth failure locks the account and says so: AccountLockedException carries the retry delay
        // and the middleware turns it into 423 with a Retry-After header, which is not a plain 401.
        var fifth = await Assert.ThrowsAsync<AccountLockedException>(() =>
            service.LoginAsync(new LoginRequest("lock@test.local", "bad")));

        Assert.Contains("locked", fifth.Message, StringComparison.OrdinalIgnoreCase);

        var user = await db.Context.Users.FirstAsync();
        Assert.NotNull(user.LockoutEndUtc);
    }

    [Fact]
    public async Task Login_OnLockedAccount_IsRejectedEvenWithTheRightPassword()
    {
        using var db = new TestDb();
        await db.SeedUserAsync("locked@test.local", "Password1");
        var user = await db.Context.Users.FirstAsync();
        user.LockoutEndUtc = db.Clock.GetUtcNow().UtcDateTime.AddMinutes(10);
        await db.Context.SaveChangesAsync();

        var service = Build(db);
        var ex = await Assert.ThrowsAsync<AccountLockedException>(() =>
            service.LoginAsync(new LoginRequest("locked@test.local", "Password1")));

        Assert.Contains("locked", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Login_ForUnknownEmail_DoesNotRevealWhetherTheAccountExists()
    {
        using var db = new TestDb();
        var service = Build(db);

        var ex = await Assert.ThrowsAsync<UnauthorizedException>(() =>
            service.LoginAsync(new LoginRequest("nobody@test.local", "Password1")));

        Assert.Equal("Invalid email or password.", ex.Message);
    }

    [Fact]
    public async Task Refresh_RotatesTheToken()
    {
        using var db = new TestDb();
        await db.SeedUserAsync("rotate@test.local", "Password1");
        var service = Build(db);

        var login = await service.LoginAsync(new LoginRequest("rotate@test.local", "Password1"));
        var refreshed = await service.RefreshAsync(new RefreshRequest(login.RefreshToken));

        Assert.NotEqual(login.RefreshToken, refreshed.RefreshToken);
        Assert.Equal(2, await db.Context.RefreshTokens.CountAsync());
    }

    [Fact]
    public async Task Refresh_WithAReusedToken_RevokesEverySession()
    {
        using var db = new TestDb();
        await db.SeedUserAsync("reuse@test.local", "Password1");
        var service = Build(db);

        var login = await service.LoginAsync(new LoginRequest("reuse@test.local", "Password1"));
        await service.RefreshAsync(new RefreshRequest(login.RefreshToken));

        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            service.RefreshAsync(new RefreshRequest(login.RefreshToken)));

        var active = await db.Context.RefreshTokens.CountAsync(t => t.RevokedAtUtc == null);
        Assert.Equal(0, active);
    }

    // ---- registration is an administrative act (finding 04) ------------------------------------

    private static void AllowUserAdministration(TestDb db) =>
        db.CurrentUser.Permissions = new[] { Erp.Application.Common.Security.Permissions.Users.Write };

    [Fact]
    public async Task Register_WithoutASignedInUser_IsRejected()
    {
        using var db = new TestDb();
        db.CurrentUser.UserId = null;
        var service = Build(db);

        await Assert.ThrowsAsync<UnauthorizedException>(() =>
            service.RegisterAsync(new RegisterRequest("anon@test.local", "Password1", "Anon", null)));

        Assert.Equal(0, await db.Context.Users.CountAsync());
    }

    [Fact]
    public async Task Register_WithoutUsersWritePermission_IsRejected()
    {
        using var db = new TestDb();
        db.CurrentUser.Permissions = Array.Empty<string>();
        var service = Build(db);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            service.RegisterAsync(new RegisterRequest("noperm@test.local", "Password1", "No Perm", null)));

        Assert.Equal(0, await db.Context.Users.CountAsync());
    }

    [Fact]
    public async Task Register_RejectsDuplicateEmail()
    {
        using var db = new TestDb();
        await db.SeedUserAsync("dupe@test.local", "Password1");
        AllowUserAdministration(db);
        var service = Build(db);

        await Assert.ThrowsAsync<ConflictException>(() =>
            service.RegisterAsync(new RegisterRequest("dupe@test.local", "Password1", "Dup", null)));
    }

    [Fact]
    public async Task Register_RejectsWeakPassword()
    {
        using var db = new TestDb();
        AllowUserAdministration(db);
        var service = Build(db);

        await Assert.ThrowsAsync<ValidationAppException>(() =>
            service.RegisterAsync(new RegisterRequest("new@test.local", "short", "New", null)));
    }

    [Fact]
    public async Task Register_CreatesUserWithNoRolesAndIssuesNoToken()
    {
        using var db = new TestDb();
        AllowUserAdministration(db);
        var service = Build(db);

        var user = await service.RegisterAsync(new RegisterRequest("fresh@test.local", "Password1", "Fresh", null));

        Assert.Equal("fresh@test.local", user.Email);
        Assert.Empty(user.Roles);
        Assert.Empty(user.Permissions);

        // The old code returned a full session here. Nothing that creates an account may hand out a token.
        Assert.Equal(0, await db.Context.RefreshTokens.CountAsync());
    }

    [Fact]
    public async Task ResetPassword_ConsumesTheToken()
    {
        using var db = new TestDb();
        await db.SeedUserAsync("reset@test.local", "Password1");
        var service = Build(db);

        var forgot = await service.ForgotPasswordAsync(new ForgotPasswordRequest("reset@test.local"));
        Assert.NotNull(forgot.ResetToken);

        await service.ResetPasswordAsync(new ResetPasswordRequest(forgot.ResetToken!, "NewPassword1"));

        await Assert.ThrowsAsync<ValidationAppException>(() =>
            service.ResetPasswordAsync(new ResetPasswordRequest(forgot.ResetToken!, "AnotherPass1")));
    }

    [Fact]
    public async Task ForgotPassword_ForUnknownEmail_StillAccepts()
    {
        using var db = new TestDb();
        var service = Build(db);

        var response = await service.ForgotPasswordAsync(new ForgotPasswordRequest("ghost@test.local"));

        Assert.True(response.Accepted);
        Assert.Null(response.ResetToken);
    }
}

using Erp.Application.Common.Approvals;
using Erp.Application.Common.IntegrationEvents;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Options;
using Erp.Application.Common.Security;
using Erp.Application.DTOs.Auth;
using Erp.Application.DTOs.Users;
using Erp.Application.Interfaces;
using Erp.Domain.Entities;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Application.Services;

public class AuthService : IAuthService
{
    private readonly IUnitOfWork _uow;
    private readonly IPasswordHasher _hasher;
    private readonly ITokenService _tokens;
    private readonly ICurrentUserService _currentUser;
    private readonly IMessageBus _bus;
    private readonly ILogger<AuthService> _logger;
    private readonly SecurityOptions _security;
    private readonly JwtOptions _jwt;
    private readonly TimeProvider _clock;

    public AuthService(
        IUnitOfWork uow,
        IPasswordHasher hasher,
        ITokenService tokens,
        ICurrentUserService currentUser,
        IMessageBus bus,
        IOptions<SecurityOptions> security,
        IOptions<JwtOptions> jwt,
        TimeProvider clock,
        ILogger<AuthService> logger)
    {
        _uow = uow;
        _hasher = hasher;
        _tokens = tokens;
        _currentUser = currentUser;
        _bus = bus;
        _logger = logger;
        _security = security.Value;
        _jwt = jwt.Value;
        _clock = clock;
    }

    public async Task<UserDto> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        // Registration is an administrative act, not a public sign-up. Without this check anyone on the
        // internet could create an account and, worse, walk away with a working access token.
        if (_currentUser.UserId is null)
            throw new UnauthorizedException("Creating an account requires a signed-in administrator.");

        if (!_currentUser.HasPermission(Permissions.Users.Write))
            throw new ForbiddenException("Creating an account requires the users.write permission.");

        IdentityRules.EnsureValidEmail(request.Email);
        IdentityRules.EnsureValidPassword(request.Password);
        IdentityRules.EnsureValidName(request.FullName, nameof(request.FullName));

        var email = IdentityRules.NormaliseEmail(request.Email);
        if (await _uow.Repository<User>().ExistsAsync(u => u.Email == email, ct))
            throw new ConflictException("An account with this email already exists.");

        var user = new User
        {
            Email = email,
            FullName = request.FullName.Trim(),
            PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim(),
            PasswordHash = _hasher.Hash(request.Password),
            IsActive = true
        };

        await _uow.Repository<User>().AddAsync(user, ct);
        await _uow.SaveChangesAsync(ct);

        // Deliberately no IssueTokensAsync here: an account with no roles has nothing to do yet, and
        // handing out a refresh token would turn "create a user" into "become a user".
        _logger.LogInformation("User {UserId} ({Email}) created by {Actor} with no roles",
            user.Id, user.Email, _currentUser.UserId);

        return UserService.ToDto(user);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var email = IdentityRules.NormaliseEmail(request.Email);
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(request.Password))
            throw new UnauthorizedException("Email and password are required.");

        var user = await LoadByIdentityAsync(u => u.Email == email, ct);
        var now = _clock.GetUtcNow().UtcDateTime;

        if (user is null)
        {
            _logger.LogWarning("Login attempt for unknown email {Email}", email);
            throw new UnauthorizedException("Invalid email or password.");
        }

        if (!user.IsActive)
            throw new ForbiddenException("This account has been disabled.");

        if (user.IsLockedOut(now))
        {
            var minutesLeft = (int)Math.Max(1, Math.Ceiling((user.LockoutEndUtc!.Value - now).TotalMinutes));
            throw new AccountLockedException(
                $"The account is locked for {minutesLeft} more minute(s) after repeated failed sign-ins.", minutesLeft);
        }

        if (!_hasher.Verify(user.PasswordHash, request.Password))
        {
            var locked = user.RegisterFailedLogin(now, _security.MaxFailedLoginAttempts,
                TimeSpan.FromMinutes(_security.LockoutMinutes));

            _uow.Repository<User>().Update(user);
            await _uow.SaveChangesAsync(ct);

            if (locked)
            {
                _logger.LogWarning("Account {UserId} locked after {Attempts} failed attempts", user.Id, _security.MaxFailedLoginAttempts);
                await _bus.PublishAsync(
                    new UserLockedEvent(Guid.NewGuid(), user.Id, user.Email, user.LockoutEndUtc, now),
                    RoutingKeys.UserLocked, ct);

                throw new AccountLockedException(
                    $"Too many failed attempts. The account is locked for {_security.LockoutMinutes} minutes.",
                    _security.LockoutMinutes);
            }

            throw new UnauthorizedException("Invalid email or password.");
        }

        user.RegisterSuccessfulLogin(now);
        _uow.Repository<User>().Update(user);

        var response = await IssueTokensAsync(user, ct);
        _logger.LogInformation("User {UserId} signed in", user.Id);
        return response;
    }

    public async Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
            throw new ValidationAppException("A refresh token is required.");

        var hash = _tokens.HashToken(request.RefreshToken);
        var now = _clock.GetUtcNow().UtcDateTime;

        var token = await _uow.Repository<RefreshToken>().Query()
            .Include(t => t.User)!.ThenInclude(u => u!.UserRoles).ThenInclude(ur => ur.Role)
            .ThenInclude(r => r!.RolePermissions).ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (token is null)
            throw new UnauthorizedException("Refresh token is not valid.");

        if (token.RevokedAtUtc is not null)
        {
            // Reuse of a rotated token: assume the token leaked and kill every session for that user.
            _logger.LogWarning("Refresh token reuse detected for user {UserId}; revoking all sessions", token.UserId);
            await RevokeAllAsync(token.UserId, now, "refresh_token_reuse", ct);
            throw new UnauthorizedException("This refresh token was already used. All sessions have been revoked.");
        }

        if (token.ExpiresAtUtc <= now)
            throw new UnauthorizedException("Refresh token has expired.");

        if (token.User is null || !token.User.IsActive)
            throw new ForbiddenException("This account has been disabled.");

        var user = token.User;
        var replacement = _tokens.CreateRefreshToken();
        var replacementHash = _tokens.HashToken(replacement);

        token.Revoke(now, _currentUser.IpAddress, "rotated", replacementHash);
        await _uow.Repository<RefreshToken>().AddAsync(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = replacementHash,
            ExpiresAtUtc = now.AddDays(_jwt.RefreshTokenDays),
            CreatedByIp = _currentUser.IpAddress
        }, ct);
        await _uow.SaveChangesAsync(ct);

        var roles = IdentityRules.RolesOf(user);
        var permissions = IdentityRules.PermissionsOf(user);
        var access = _tokens.CreateAccessToken(user, roles, permissions);

        return new AuthResponse(user.Id, user.Email, user.FullName, access.Token, access.ExpiresAtUtc,
            replacement, now.AddDays(_jwt.RefreshTokenDays), roles, permissions, OwnCeiling(user));
    }

    public async Task LogoutAsync(LogoutRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken)) return;

        var hash = _tokens.HashToken(request.RefreshToken);
        var token = await _uow.Repository<RefreshToken>().FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is null || token.RevokedAtUtc is not null) return;

        token.Revoke(_clock.GetUtcNow().UtcDateTime, _currentUser.IpAddress, "logout");
        _uow.Repository<RefreshToken>().Update(token);
        await _uow.SaveChangesAsync(ct);
    }

    public async Task<ForgotPasswordResponse> ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct = default)
    {
        var email = IdentityRules.NormaliseEmail(request.Email);
        var user = await _uow.Repository<User>().FirstOrDefaultAsync(u => u.Email == email, ct);

        // Always answer the same way: the endpoint must not reveal which emails exist.
        if (user is null || !user.IsActive)
        {
            _logger.LogInformation("Password reset requested for unknown or inactive email {Email}", email);
            return new ForgotPasswordResponse(true, null);
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        var rawToken = _tokens.CreateRefreshToken();

        await _uow.Repository<PasswordResetToken>().AddAsync(new PasswordResetToken
        {
            UserId = user.Id,
            TokenHash = _tokens.HashToken(rawToken),
            ExpiresAtUtc = now.AddMinutes(_security.PasswordResetTokenMinutes)
        }, ct);
        await _uow.SaveChangesAsync(ct);

        if (_security.ExposeResetTokenInResponse)
        {
            // Only reachable when Security:ExposeResetTokenInResponse is deliberately on (startup refuses it
            // outside Development), so this line is the development shortcut speaking, not a default.
            _logger.LogWarning("Password reset token for {Email} returned in the response because "
                               + "Security:ExposeResetTokenInResponse is on: {Token}", email, rawToken);
            return new ForgotPasswordResponse(true, rawToken);
        }

        _logger.LogInformation("Password reset token issued for {UserId}; delivery is not configured in this build", user.Id);
        return new ForgotPasswordResponse(true, null);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default)
    {
        IdentityRules.EnsureValidPassword(request.NewPassword);

        if (string.IsNullOrWhiteSpace(request.Token))
            throw new ValidationAppException("A reset token is required.");

        var hash = _tokens.HashToken(request.Token);
        var now = _clock.GetUtcNow().UtcDateTime;

        var token = await _uow.Repository<PasswordResetToken>().Query()
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (token is null || !token.IsUsable(now) || token.User is null)
            throw new ValidationAppException("The reset token is invalid or has expired.");

        token.User.PasswordHash = _hasher.Hash(request.NewPassword);
        token.User.SecurityStamp = Guid.NewGuid().ToString("N");
        token.UsedAtUtc = now;

        _uow.Repository<User>().Update(token.User);
        _uow.Repository<PasswordResetToken>().Update(token);

        await RevokeAllAsync(token.UserId, now, "password_reset", ct, save: false);
        await _uow.SaveChangesAsync(ct);

        _logger.LogInformation("Password reset completed for user {UserId}", token.UserId);
    }

    public async Task ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException("Not signed in.");
        IdentityRules.EnsureValidPassword(request.NewPassword);

        var user = await _uow.Repository<User>().GetByIdAsync(userId, ct)
                   ?? throw new NotFoundException("User", userId);

        if (!_hasher.Verify(user.PasswordHash, request.CurrentPassword))
            throw new UnauthorizedException("The current password is not correct.");

        var now = _clock.GetUtcNow().UtcDateTime;
        user.PasswordHash = _hasher.Hash(request.NewPassword);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        _uow.Repository<User>().Update(user);

        await RevokeAllAsync(userId, now, "password_changed", ct, save: false);
        await _uow.SaveChangesAsync(ct);
    }

    public async Task<UserDto> GetCurrentUserAsync(CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException("Not signed in.");
        var user = await LoadByIdentityAsync(u => u.Id == userId, ct)
                   ?? throw new NotFoundException("User", userId);

        // The branch this person runs, from their employee record: the same lookup the order policy uses,
        // so the interface can tell a branch manager what "their branch" is without guessing.
        var branchId = await _uow.Repository<Employee>().Query().AsNoTracking()
            .Where(e => e.UserId == userId && e.IsActive)
            .Select(e => (Guid?)e.BranchId)
            .FirstOrDefaultAsync(ct);

        return UserService.ToDto(user) with { ApprovalCeiling = OwnCeiling(user), BranchId = branchId };
    }

    /// <summary>
    /// The caller's own ceiling, read from the roles already loaded with the user, so showing somebody their
    /// own limits costs no extra query and needs no permission beyond being signed in.
    /// </summary>
    private static ApprovalCeilingDto? OwnCeiling(User user) =>
        ApprovalPolicyReader.ToOwnCeilingDto(ApprovalPolicyReader.Aggregate(ApprovalPolicyReader.CeilingsOf(user)));

    private async Task<AuthResponse> IssueTokensAsync(User user, CancellationToken ct)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var roles = IdentityRules.RolesOf(user);
        var permissions = IdentityRules.PermissionsOf(user);

        var access = _tokens.CreateAccessToken(user, roles, permissions);
        var refresh = _tokens.CreateRefreshToken();

        await _uow.Repository<RefreshToken>().AddAsync(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = _tokens.HashToken(refresh),
            ExpiresAtUtc = now.AddDays(_jwt.RefreshTokenDays),
            CreatedByIp = _currentUser.IpAddress
        }, ct);

        await _uow.SaveChangesAsync(ct);

        return new AuthResponse(user.Id, user.Email, user.FullName, access.Token, access.ExpiresAtUtc,
            refresh, now.AddDays(_jwt.RefreshTokenDays), roles, permissions, OwnCeiling(user));
    }

    private Task<User?> LoadByIdentityAsync(System.Linq.Expressions.Expression<Func<User, bool>> predicate, CancellationToken ct) =>
        _uow.Repository<User>().Query()
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
            .ThenInclude(r => r!.RolePermissions).ThenInclude(rp => rp.Permission)
            .FirstOrDefaultAsync(predicate, ct);

    private async Task RevokeAllAsync(Guid userId, DateTime now, string reason, CancellationToken ct, bool save = true)
    {
        var active = await _uow.Repository<RefreshToken>().Query()
            .Where(t => t.UserId == userId && t.RevokedAtUtc == null)
            .ToListAsync(ct);

        foreach (var token in active)
        {
            token.Revoke(now, _currentUser.IpAddress, reason);
            _uow.Repository<RefreshToken>().Update(token);
        }

        if (save) await _uow.SaveChangesAsync(ct);
    }
}

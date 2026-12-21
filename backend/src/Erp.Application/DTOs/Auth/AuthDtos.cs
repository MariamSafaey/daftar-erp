namespace Erp.Application.DTOs.Auth;

public record RegisterRequest(string Email, string Password, string FullName, string? PhoneNumber);

public record LoginRequest(string Email, string Password);

public record RefreshRequest(string RefreshToken);

public record LogoutRequest(string RefreshToken);

public record ForgotPasswordRequest(string Email);

public record ResetPasswordRequest(string Token, string NewPassword);

public record ChangePasswordRequest(string CurrentPassword, string NewPassword);

/// <summary>
/// What the signed-in caller may commit on their own, so a salesperson or a branch manager can see their own
/// limits without holding roles.read. A null ceiling on a dimension means that dimension is unlimited, the
/// same convention the roles and approval-chain endpoints use. The whole object is null when the caller has
/// no ceiling to show: no role, nothing configured on it, or an unlimited role such as the administrators'.
/// </summary>
public record ApprovalCeilingDto(
    decimal? MaxDiscountPercent,
    decimal? MaxOrderTotal,
    int ApprovalLevel,
    string? RoleName);

public record AuthResponse(
    Guid UserId,
    string Email,
    string FullName,
    string AccessToken,
    DateTime AccessTokenExpiresAtUtc,
    string RefreshToken,
    DateTime RefreshTokenExpiresAtUtc,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    ApprovalCeilingDto? ApprovalCeiling = null);

public record ForgotPasswordResponse(bool Accepted, string? ResetToken);

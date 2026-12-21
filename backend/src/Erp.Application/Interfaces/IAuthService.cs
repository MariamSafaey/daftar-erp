using Erp.Application.DTOs.Auth;
using Erp.Application.DTOs.Users;

namespace Erp.Application.Interfaces;

public interface IAuthService
{
    /// <summary>
    /// Creates an account with no roles. Requires a signed-in caller holding users.write, and never issues
    /// a session: a new account cannot use the API until an administrator grants it a role.
    /// </summary>
    Task<UserDto> RegisterAsync(RegisterRequest request, CancellationToken ct = default);
    Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default);
    Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken ct = default);
    Task LogoutAsync(LogoutRequest request, CancellationToken ct = default);
    Task<ForgotPasswordResponse> ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct = default);
    Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default);
    Task ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct = default);
    Task<UserDto> GetCurrentUserAsync(CancellationToken ct = default);
}

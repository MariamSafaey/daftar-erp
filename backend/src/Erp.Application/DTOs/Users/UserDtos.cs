using Erp.Application.Common.Models;
using Erp.Application.DTOs.Auth;

namespace Erp.Application.DTOs.Users;

public record UserDto(
    Guid Id,
    string Email,
    string FullName,
    string? PhoneNumber,
    bool IsActive,
    bool IsLockedOut,
    DateTime? LockoutEndUtc,
    DateTime? LastLoginAtUtc,
    DateTime CreatedAt,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    ApprovalCeilingDto? ApprovalCeiling = null,
    Guid? BranchId = null);

public record CreateUserRequest(
    string Email,
    string Password,
    string FullName,
    string? PhoneNumber,
    IReadOnlyList<string>? Roles);

public record UpdateUserRequest(string FullName, string? PhoneNumber, bool IsActive);

public record AssignRolesRequest(IReadOnlyList<string> Roles);

public class UserQuery : PaginationParams
{
    public bool? IsActive { get; set; }
    public string? Role { get; set; }
}

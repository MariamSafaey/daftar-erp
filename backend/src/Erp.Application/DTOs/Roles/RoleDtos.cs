namespace Erp.Application.DTOs.Roles;

/// <summary>
/// A role and what it may commit unaided. The ceiling fields are what the roles screen edits; a null
/// ceiling on a dimension means that role has no limit on it.
/// </summary>
public record RoleDto(
    Guid Id,
    string Name,
    string? Description,
    bool IsSystemRole,
    IReadOnlyList<string> Permissions,
    int ApprovalLevel = 0,
    decimal? MaxDiscountPercent = null,
    decimal? MaxOrderTotal = null);

public record CreateRoleRequest(
    string Name,
    string? Description,
    IReadOnlyList<string>? Permissions,
    int ApprovalLevel = 0,
    decimal? MaxDiscountPercent = null,
    decimal? MaxOrderTotal = null);

public record UpdateRoleRequest(string Name, string? Description);

public record SetRolePermissionsRequest(IReadOnlyList<string> Permissions);

/// <summary>Everything the roles screen can change about a ceiling in one call.</summary>
public record SetRoleCeilingRequest(decimal? MaxDiscountPercent, decimal? MaxOrderTotal, int ApprovalLevel);

public record PermissionDto(string Code, string Group, string? Description);

/// <summary>
/// One rung of the approval ladder, for the screen that shows who approves what. <c>CanDecide</c> is false
/// when the role sits on the ladder but does not hold the approvals.decide permission, so nothing can be
/// escalated to it.
/// </summary>
public record ApprovalChainEntryDto(
    Guid RoleId, string RoleName, int ApprovalLevel,
    decimal? MaxDiscountPercent, decimal? MaxOrderTotal, bool CanDecide);

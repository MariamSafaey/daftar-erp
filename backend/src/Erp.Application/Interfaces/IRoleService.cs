using Erp.Application.DTOs.Roles;

namespace Erp.Application.Interfaces;

public interface IRoleService
{
    Task<IReadOnlyList<RoleDto>> GetAllAsync(CancellationToken ct = default);
    Task<RoleDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<RoleDto> CreateAsync(CreateRoleRequest request, CancellationToken ct = default);
    Task<RoleDto> UpdateAsync(Guid id, UpdateRoleRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<RoleDto> SetPermissionsAsync(Guid id, SetRolePermissionsRequest request, CancellationToken ct = default);
    Task<RoleDto> SetCeilingAsync(Guid id, SetRoleCeilingRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<ApprovalChainEntryDto>> GetApprovalChainAsync(CancellationToken ct = default);
    Task<IReadOnlyList<PermissionDto>> GetPermissionsAsync(CancellationToken ct = default);
}

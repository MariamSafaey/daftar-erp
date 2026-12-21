using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Security;
using Erp.Application.DTOs.Roles;
using Erp.Application.Interfaces;
using Erp.Application.Common.Approvals;
using Erp.Domain.Entities;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Erp.Application.Services;

public class RoleService : IRoleService
{
    private readonly IUnitOfWork _uow;
    private readonly ILogger<RoleService> _logger;

    public RoleService(IUnitOfWork uow, ILogger<RoleService> logger)
    {
        _uow = uow;
        _logger = logger;
    }

    public async Task<IReadOnlyList<RoleDto>> GetAllAsync(CancellationToken ct = default)
    {
        var roles = await _uow.Repository<Role>().Query()
            .AsNoTracking()
            .Include(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
            .OrderBy(r => r.Name)
            .ToListAsync(ct);

        return roles.Select(ToDto).ToList();
    }

    public async Task<RoleDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var role = await LoadAsync(id, tracking: false, ct) ?? throw new NotFoundException("Role", id);
        return ToDto(role);
    }

    public async Task<RoleDto> CreateAsync(CreateRoleRequest request, CancellationToken ct = default)
    {
        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length < 2)
            throw new ValidationAppException(new Dictionary<string, string[]> { ["name"] = new[] { "Role name is required." } });

        if (await _uow.Repository<Role>().ExistsAsync(r => r.Name == name, ct))
            throw new ConflictException($"A role named '{name}' already exists.");

        var permissions = await ResolvePermissionsAsync(request.Permissions, ct);
        var role = new Role { Name = name, Description = request.Description?.Trim() };
        role.SetCeiling(request.MaxDiscountPercent, request.MaxOrderTotal, request.ApprovalLevel);

        foreach (var permission in permissions)
            role.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = permission.Id, Permission = permission });

        await _uow.Repository<Role>().AddAsync(role, ct);
        await _uow.SaveChangesAsync(ct);
        _logger.LogInformation("Role {Role} created with {Count} permissions", name, permissions.Count);
        return ToDto(role);
    }

    public async Task<RoleDto> UpdateAsync(Guid id, UpdateRoleRequest request, CancellationToken ct = default)
    {
        var role = await LoadAsync(id, tracking: true, ct) ?? throw new NotFoundException("Role", id);

        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length < 2)
            throw new ValidationAppException(new Dictionary<string, string[]> { ["name"] = new[] { "Role name is required." } });

        if (!string.Equals(name, role.Name, StringComparison.OrdinalIgnoreCase) &&
            await _uow.Repository<Role>().ExistsAsync(r => r.Name == name, ct))
            throw new ConflictException($"A role named '{name}' already exists.");

        if (role.IsSystemRole && !string.Equals(name, role.Name, StringComparison.Ordinal))
            throw new ConflictException("A system role cannot be renamed.");

        role.Name = name;
        role.Description = request.Description?.Trim();

        _uow.Repository<Role>().Update(role);
        await _uow.SaveChangesAsync(ct);
        return ToDto(role);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var role = await LoadAsync(id, tracking: true, ct) ?? throw new NotFoundException("Role", id);

        if (role.IsSystemRole)
            throw new ConflictException("System roles cannot be deleted.");

        var inUse = await _uow.Repository<User>().CountAsync(u => u.UserRoles.Any(ur => ur.RoleId == id), ct);
        if (inUse > 0)
            throw new ConflictException($"This role is assigned to {inUse} user(s). Remove it from them first.");

        _uow.Repository<Role>().Remove(role);
        await _uow.SaveChangesAsync(ct);
        _logger.LogInformation("Role {RoleId} deleted", id);
    }

    public async Task<RoleDto> SetPermissionsAsync(Guid id, SetRolePermissionsRequest request, CancellationToken ct = default)
    {
        var role = await LoadAsync(id, tracking: true, ct) ?? throw new NotFoundException("Role", id);

        if (role.Name == RoleNames.SuperAdmin)
            throw new ConflictException("SuperAdmin always holds every permission and cannot be edited.");

        var permissions = await ResolvePermissionsAsync(request.Permissions, ct);

        role.RolePermissions.Clear();
        foreach (var permission in permissions)
            role.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = permission.Id, Permission = permission });

        _uow.Repository<Role>().Update(role);
        await _uow.SaveChangesAsync(ct);
        return ToDto(role);
    }

    /// <summary>
    /// Edits what a role may commit unaided. This is the write behind the roles screen, and it takes effect
    /// on the next order: nothing is cached and no restart is involved.
    /// </summary>
    public async Task<RoleDto> SetCeilingAsync(Guid id, SetRoleCeilingRequest request, CancellationToken ct = default)
    {
        var role = await LoadAsync(id, tracking: true, ct) ?? throw new NotFoundException("Role", id);

        if (role.Name == RoleNames.SuperAdmin)
            throw new ConflictException("SuperAdmin sits at the top of the approval ladder and cannot be capped.");

        role.SetCeiling(request.MaxDiscountPercent, request.MaxOrderTotal, request.ApprovalLevel);

        _uow.Repository<Role>().Update(role);
        await _uow.SaveChangesAsync(ct);

        _logger.LogInformation(
            "Role {Role} ceiling set to {Discount}% / {Total} at approval level {Level}",
            role.Name, request.MaxDiscountPercent, request.MaxOrderTotal, request.ApprovalLevel);

        return ToDto(role);
    }

    /// <summary>
    /// The ladder as the approvals screen shows it: every role that can receive an escalation, in order,
    /// with what it may approve on its own and whether it can actually decide.
    /// </summary>
    public async Task<IReadOnlyList<ApprovalChainEntryDto>> GetApprovalChainAsync(CancellationToken ct = default)
    {
        var ladder = await ApprovalPolicyReader.LadderAsync(_uow, ct);

        var roles = await _uow.Repository<Role>().Query()
            .AsNoTracking()
            .Where(r => r.ApprovalLevel > 0)
            .OrderBy(r => r.ApprovalLevel).ThenBy(r => r.Name)
            .Select(r => new { r.Id, r.Name, r.ApprovalLevel, r.MaxDiscountPercent, r.MaxOrderTotal })
            .ToListAsync(ct);

        return roles.Select(r => new ApprovalChainEntryDto(
            r.Id, r.Name, r.ApprovalLevel, r.MaxDiscountPercent, r.MaxOrderTotal,
            ladder.Any(step => step.Label == r.Name && step.CanDecide))).ToList();
    }

    public async Task<IReadOnlyList<PermissionDto>> GetPermissionsAsync(CancellationToken ct = default)
    {
        var permissions = await _uow.Repository<Permission>().Query().AsNoTracking()
            .OrderBy(p => p.Group).ThenBy(p => p.Code).ToListAsync(ct);

        return permissions.Select(p => new PermissionDto(p.Code, p.Group, p.Description)).ToList();
    }

    private Task<Role?> LoadAsync(Guid id, bool tracking, CancellationToken ct)
    {
        IQueryable<Role> query = _uow.Repository<Role>().Query()
            .Include(r => r.RolePermissions).ThenInclude(rp => rp.Permission);

        if (!tracking) query = query.AsNoTracking();
        return query.FirstOrDefaultAsync(r => r.Id == id, ct);
    }

    private async Task<List<Permission>> ResolvePermissionsAsync(IReadOnlyList<string>? codes, CancellationToken ct)
    {
        if (codes is null || codes.Count == 0) return new List<Permission>();

        var wanted = codes.Select(c => c.Trim()).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var all = await _uow.Repository<Permission>().Query().ToListAsync(ct);

        var missing = wanted.Where(w => all.All(p => !string.Equals(p.Code, w, StringComparison.OrdinalIgnoreCase))).ToList();
        if (missing.Count > 0)
            throw new ValidationAppException(new Dictionary<string, string[]>
            {
                ["permissions"] = new[] { $"Unknown permission(s): {string.Join(", ", missing)}." }
            });

        return all.Where(p => wanted.Contains(p.Code, StringComparer.OrdinalIgnoreCase)).ToList();
    }

    private static RoleDto ToDto(Role role) => new(
        role.Id,
        role.Name,
        role.Description,
        role.IsSystemRole,
        role.RolePermissions.Select(rp => rp.Permission?.Code ?? string.Empty)
            .Where(c => c.Length > 0).Distinct().OrderBy(c => c).ToList(),
        role.ApprovalLevel,
        role.MaxDiscountPercent,
        role.MaxOrderTotal);
}

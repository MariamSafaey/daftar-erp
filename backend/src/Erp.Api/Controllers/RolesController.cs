using Asp.Versioning;
using Erp.Api.Security;
using Erp.Application.Common.Security;
using Erp.Application.DTOs.Roles;
using Erp.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/roles")]
[Authorize]
[Produces("application/json")]
public class RolesController : ControllerBase
{
    private readonly IRoleService _roles;

    public RolesController(IRoleService roles) => _roles = roles;

    [HttpGet]
    [HasPermission(Permissions.Roles.Read)]
    public async Task<ActionResult<IReadOnlyList<RoleDto>>> GetAll(CancellationToken ct) =>
        Ok(await _roles.GetAllAsync(ct));

    [HttpGet("{id:guid}")]
    [HasPermission(Permissions.Roles.Read)]
    public async Task<ActionResult<RoleDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await _roles.GetByIdAsync(id, ct));

    [HttpPost]
    [HasPermission(Permissions.Roles.Write)]
    [ProducesResponseType(typeof(RoleDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<RoleDto>> Create(CreateRoleRequest request, CancellationToken ct)
    {
        var role = await _roles.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = role.Id, version = "1" }, role);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(Permissions.Roles.Write)]
    public async Task<ActionResult<RoleDto>> Update(Guid id, UpdateRoleRequest request, CancellationToken ct) =>
        Ok(await _roles.UpdateAsync(id, request, ct));

    [HttpDelete("{id:guid}")]
    [HasPermission(Permissions.Roles.Write)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await _roles.DeleteAsync(id, ct);
        return NoContent();
    }

    [HttpPut("{id:guid}/permissions")]
    [HasPermission(Permissions.Roles.Write)]
    public async Task<ActionResult<RoleDto>> SetPermissions(Guid id, SetRolePermissionsRequest request, CancellationToken ct) =>
        Ok(await _roles.SetPermissionsAsync(id, request, ct));

    [HttpPut("{id:guid}/ceiling")]
    [HasPermission(Permissions.Roles.Write)]
    public async Task<ActionResult<RoleDto>> SetCeiling(Guid id, SetRoleCeilingRequest request, CancellationToken ct) =>
        Ok(await _roles.SetCeilingAsync(id, request, ct));

    [HttpGet("approval-chain")]
    [HasPermission(Permissions.Roles.Read)]
    public async Task<ActionResult<IReadOnlyList<ApprovalChainEntryDto>>> GetApprovalChain(CancellationToken ct) =>
        Ok(await _roles.GetApprovalChainAsync(ct));

    [HttpGet("/api/v{version:apiVersion}/permissions")]
    [HasPermission(Permissions.Roles.Read)]
    public async Task<ActionResult<IReadOnlyList<PermissionDto>>> GetPermissions(CancellationToken ct) =>
        Ok(await _roles.GetPermissionsAsync(ct));
}

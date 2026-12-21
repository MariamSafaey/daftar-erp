using Asp.Versioning;
using Erp.Api.Security;
using Erp.Application.Common.Models;
using Erp.Application.Common.Security;
using Erp.Application.DTOs.Users;
using Erp.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/users")]
[Authorize]
[Produces("application/json")]
public class UsersController : ControllerBase
{
    private readonly IUserService _users;

    public UsersController(IUserService users) => _users = users;

    [HttpGet]
    [HasPermission(Permissions.Users.Read)]
    public async Task<ActionResult<PagedResult<UserDto>>> GetPaged([FromQuery] UserQuery query, CancellationToken ct) =>
        Ok(await _users.GetPagedAsync(query, ct));

    [HttpGet("{id:guid}")]
    [HasPermission(Permissions.Users.Read)]
    public async Task<ActionResult<UserDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await _users.GetByIdAsync(id, ct));

    [HttpPost]
    [HasPermission(Permissions.Users.Write)]
    [ProducesResponseType(typeof(UserDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<UserDto>> Create(CreateUserRequest request, CancellationToken ct)
    {
        var user = await _users.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = user.Id, version = "1" }, user);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(Permissions.Users.Write)]
    public async Task<ActionResult<UserDto>> Update(Guid id, UpdateUserRequest request, CancellationToken ct) =>
        Ok(await _users.UpdateAsync(id, request, ct));

    [HttpDelete("{id:guid}")]
    [HasPermission(Permissions.Users.Write)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await _users.DeleteAsync(id, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/roles")]
    [HasPermission(Permissions.Users.Write)]
    public async Task<ActionResult<UserDto>> AssignRoles(Guid id, AssignRolesRequest request, CancellationToken ct) =>
        Ok(await _users.AssignRolesAsync(id, request, ct));

    [HttpPost("{id:guid}/lock")]
    [HasPermission(Permissions.Users.Write)]
    public async Task<ActionResult<UserDto>> Lock(Guid id, [FromQuery] int? minutes, CancellationToken ct) =>
        Ok(await _users.LockAsync(id, minutes, ct));

    [HttpPost("{id:guid}/unlock")]
    [HasPermission(Permissions.Users.Write)]
    public async Task<ActionResult<UserDto>> Unlock(Guid id, CancellationToken ct) =>
        Ok(await _users.UnlockAsync(id, ct));
}

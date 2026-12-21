using Asp.Versioning;
using Erp.Api.Security;
using Erp.Application.Common.Models;
using Erp.Application.Common.Security;
using Erp.Application.DTOs.Organization;
using Erp.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/branches")]
[Authorize]
[Produces("application/json")]
public class BranchesController : ControllerBase
{
    private readonly IBranchService _branches;

    public BranchesController(IBranchService branches) => _branches = branches;

    [HttpGet]
    [HasPermission(Permissions.Branches.Read)]
    public async Task<ActionResult<PagedResult<BranchDto>>> GetPaged([FromQuery] BranchQuery query, CancellationToken ct) =>
        Ok(await _branches.GetPagedAsync(query, ct));

    [HttpGet("{id:guid}")]
    [HasPermission(Permissions.Branches.Read)]
    public async Task<ActionResult<BranchDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await _branches.GetByIdAsync(id, ct));

    [HttpPost]
    [HasPermission(Permissions.Branches.Write)]
    [ProducesResponseType(typeof(BranchDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<BranchDto>> Create(CreateBranchRequest request, CancellationToken ct)
    {
        var branch = await _branches.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = branch.Id, version = "1" }, branch);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(Permissions.Branches.Write)]
    public async Task<ActionResult<BranchDto>> Update(Guid id, UpdateBranchRequest request, CancellationToken ct) =>
        Ok(await _branches.UpdateAsync(id, request, ct));

    [HttpDelete("{id:guid}")]
    [HasPermission(Permissions.Branches.Write)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await _branches.DeleteAsync(id, ct);
        return NoContent();
    }
}

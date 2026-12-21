using Asp.Versioning;
using Erp.Api.Security;
using Erp.Application.Common.Models;
using Erp.Application.Common.Security;
using Erp.Application.DTOs.Governance;
using Erp.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Erp.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/approvals")]
[Authorize]
[Produces("application/json")]
public class ApprovalsController : ControllerBase
{
    private readonly IApprovalService _approvals;

    public ApprovalsController(IApprovalService approvals) => _approvals = approvals;

    [HttpGet]
    [HasPermission(Permissions.Approvals.Read)]
    public async Task<ActionResult<PagedResult<ApprovalDto>>> GetPaged([FromQuery] ApprovalQuery query, CancellationToken ct) =>
        Ok(await _approvals.GetPagedAsync(query, ct));

    [HttpGet("{id:guid}")]
    [HasPermission(Permissions.Approvals.Read)]
    public async Task<ActionResult<ApprovalDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await _approvals.GetByIdAsync(id, ct));

    [HttpPost]
    [HasPermission(Permissions.Approvals.Read)]
    [ProducesResponseType(typeof(ApprovalDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<ApprovalDto>> Create(CreateApprovalRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await _approvals.CreateAsync(request, ct));

    [HttpPost("{id:guid}/approve")]
    [HasPermission(Permissions.Approvals.Decide)]
    [EnableRateLimiting("write")]
    public async Task<ActionResult<ApprovalDto>> Approve(Guid id, DecideApprovalRequest request, CancellationToken ct) =>
        Ok(await _approvals.ApproveAsync(id, request, ct));

    [HttpPost("{id:guid}/reject")]
    [HasPermission(Permissions.Approvals.Decide)]
    [EnableRateLimiting("write")]
    public async Task<ActionResult<ApprovalDto>> Reject(Guid id, DecideApprovalRequest request, CancellationToken ct) =>
        Ok(await _approvals.RejectAsync(id, request, ct));
}

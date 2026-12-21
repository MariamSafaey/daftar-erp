using Asp.Versioning;
using Erp.Api.Security;
using Erp.Application.Common.Models;
using Erp.Application.Common.Security;
using Erp.Application.DTOs.Governance;
using Erp.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/audit-logs")]
[Authorize]
[Produces("application/json")]
public class AuditLogsController : ControllerBase
{
    private readonly IAuditQueryService _audit;

    public AuditLogsController(IAuditQueryService audit) => _audit = audit;

    [HttpGet]
    [HasPermission(Permissions.Audit.Read)]
    public async Task<ActionResult<PagedResult<AuditLogDto>>> GetPaged([FromQuery] AuditLogQuery query, CancellationToken ct) =>
        Ok(await _audit.GetPagedAsync(query, ct));

    /// <summary>
    /// Every audited entity and field with a stable key and an English fallback label, so the interface can
    /// translate field names instead of printing a property name in the middle of an Arabic sentence.
    /// </summary>
    [HttpGet("fields")]
    [HasPermission(Permissions.Audit.Read)]
    public async Task<ActionResult<IReadOnlyList<AuditEntityFieldsDto>>> GetFields(CancellationToken ct) =>
        Ok(await _audit.GetFieldCatalogueAsync(ct));
}

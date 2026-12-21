using Asp.Versioning;
using Erp.Api.Security;
using Erp.Application.Common.Models;
using Erp.Application.Common.Security;
using Erp.Application.DTOs.Catalog;
using Erp.Application.DTOs.Governance;
using Erp.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Erp.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/stock")]
[Authorize]
[Produces("application/json")]
public class StockController : ControllerBase
{
    private readonly IStockService _stock;

    public StockController(IStockService stock) => _stock = stock;

    [HttpGet]
    [HasPermission(Permissions.Stock.Read)]
    public async Task<ActionResult<PagedResult<StockLevelDto>>> GetLevels([FromQuery] StockQuery query, CancellationToken ct) =>
        Ok(await _stock.GetLevelsAsync(query, ct));

    [HttpPost("adjustments")]
    [HasPermission(Permissions.Stock.Adjust)]
    [EnableRateLimiting("write")]
    [ProducesResponseType(typeof(StockMovementDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApprovalDto), StatusCodes.Status202Accepted)]
    public async Task<ActionResult> Adjust(AdjustStockRequest request, CancellationToken ct)
    {
        var result = await _stock.AdjustAsync(request, ct);

        // 201 when the stock moved, 202 when the request is queued for an approver.
        return result.Applied
            ? StatusCode(StatusCodes.Status201Created, result.Movement)
            : StatusCode(StatusCodes.Status202Accepted, result.Approval);
    }

    [HttpPost("transfers")]
    [HasPermission(Permissions.Stock.Adjust)]
    [EnableRateLimiting("write")]
    [ProducesResponseType(typeof(IReadOnlyList<StockMovementDto>), StatusCodes.Status201Created)]
    public async Task<ActionResult<IReadOnlyList<StockMovementDto>>> Transfer(TransferStockRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await _stock.TransferAsync(request, ct));

    [HttpGet("movements")]
    [HasPermission(Permissions.Stock.Read)]
    public async Task<ActionResult<PagedResult<StockMovementDto>>> GetMovements([FromQuery] StockMovementQuery query, CancellationToken ct) =>
        Ok(await _stock.GetMovementsAsync(query, ct));
}

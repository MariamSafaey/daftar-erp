using Asp.Versioning;
using Erp.Api.Security;
using Erp.Application.Common.Models;
using Erp.Application.Common.Security;
using Erp.Application.DTOs.Governance;
using Erp.Application.DTOs.Sales;
using Erp.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Erp.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/orders")]
[Authorize]
[Produces("application/json")]
public class OrdersController : ControllerBase
{
    private readonly IOrderService _orders;

    public OrdersController(IOrderService orders) => _orders = orders;

    [HttpGet]
    [HasPermission(Permissions.Orders.Read)]
    public async Task<ActionResult<PagedResult<OrderDto>>> GetPaged([FromQuery] OrderQuery query, CancellationToken ct) =>
        Ok(await _orders.GetPagedAsync(query, ct));

    [HttpGet("{id:guid}")]
    [HasPermission(Permissions.Orders.Read)]
    public async Task<ActionResult<OrderDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await _orders.GetByIdAsync(id, ct));

    [HttpPost]
    [HasPermission(Permissions.Orders.Write)]
    [EnableRateLimiting("write")]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<OrderDto>> Create(CreateOrderRequest request, CancellationToken ct)
    {
        var order = await _orders.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = order.Id, version = "1" }, order);
    }

    /// <summary>
    /// Edits a draft order. A salesperson may edit only an order they raised, a branch manager any order in
    /// their branch, an administrator any order - and nobody may edit one that has left draft, where the
    /// answer is cancel or return. The refusal comes back in Arabic with a code the client can translate.
    /// </summary>
    [HttpPut("{id:guid}")]
    [HasPermission(Permissions.Orders.Write)]
    [EnableRateLimiting("write")]
    public async Task<ActionResult<OrderDto>> Update(Guid id, UpdateOrderRequest request, CancellationToken ct) =>
        Ok(await _orders.UpdateAsync(id, request, ct));

    /// <summary>
    /// Soft-deletes a draft order: the row and its lines stay in the database, marked deleted, and the audit
    /// trail keeps the before and after. Refused once the order has left draft or moved any stock.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [HasPermission(Permissions.Orders.Write)]
    [EnableRateLimiting("write")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await _orders.DeleteAsync(id, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/confirm")]
    [HasPermission(Permissions.Orders.Write)]
    [EnableRateLimiting("write")]
    public async Task<ActionResult<OrderDto>> Confirm(Guid id, CancellationToken ct) =>
        Ok(await _orders.ConfirmAsync(id, ct));

    [HttpPost("{id:guid}/cancel")]
    [HasPermission(Permissions.Orders.Write)]
    [EnableRateLimiting("write")]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApprovalDto), StatusCodes.Status202Accepted)]
    public async Task<ActionResult> Cancel(Guid id, CancelOrderRequest request, CancellationToken ct)
    {
        var result = await _orders.CancelAsync(id, request, ct);

        // 200 when the order is cancelled, 202 when the cancellation needs an approver.
        return result.Cancelled
            ? Ok(result.Order)
            : StatusCode(StatusCodes.Status202Accepted, result.Approval);
    }

    [HttpPost("{id:guid}/ship")]
    [HasPermission(Permissions.Orders.Write)]
    public async Task<ActionResult<OrderDto>> Ship(Guid id, CancellationToken ct) =>
        Ok(await _orders.ShipAsync(id, ct));

    [HttpPost("{id:guid}/complete")]
    [HasPermission(Permissions.Orders.Write)]
    public async Task<ActionResult<OrderDto>> Complete(Guid id, CancellationToken ct) =>
        Ok(await _orders.CompleteAsync(id, ct));
}

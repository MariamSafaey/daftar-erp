using Asp.Versioning;
using Erp.Api.Security;
using Erp.Application.Common.Security;
using Erp.Application.DTOs.Sales;
using Erp.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Erp.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}")]
[Authorize]
[Produces("application/json")]
public class PaymentsController : ControllerBase
{
    private readonly IPaymentService _payments;

    public PaymentsController(IPaymentService payments) => _payments = payments;

    [HttpGet("orders/{orderId:guid}/payments")]
    [HasPermission(Permissions.Payments.Read)]
    public async Task<ActionResult<IReadOnlyList<PaymentDto>>> GetForOrder(Guid orderId, CancellationToken ct) =>
        Ok(await _payments.GetForOrderAsync(orderId, ct));

    [HttpPost("orders/{orderId:guid}/payments")]
    [HasPermission(Permissions.Payments.Write)]
    [EnableRateLimiting("write")]
    [ProducesResponseType(typeof(PaymentDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<PaymentDto>> Record(Guid orderId, CreatePaymentRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await _payments.RecordAsync(orderId, request, ct));

    [HttpGet("payments/{id:guid}")]
    [HasPermission(Permissions.Payments.Read)]
    public async Task<ActionResult<PaymentDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await _payments.GetByIdAsync(id, ct));

    [HttpPost("payments/{id:guid}/refund")]
    [HasPermission(Permissions.Payments.Write)]
    [EnableRateLimiting("write")]
    public async Task<ActionResult<PaymentDto>> Refund(Guid id, CancellationToken ct) =>
        Ok(await _payments.RefundAsync(id, ct));
}

using Asp.Versioning;
using Erp.Api.Security;
using Erp.Application.Common.Models;
using Erp.Application.Common.Security;
using Erp.Application.DTOs.Sales;
using Erp.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Erp.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/customers")]
[Authorize]
[Produces("application/json")]
public class CustomersController : ControllerBase
{
    private readonly ICustomerService _customers;

    public CustomersController(ICustomerService customers) => _customers = customers;

    [HttpGet]
    [HasPermission(Permissions.Orders.Read)]
    public async Task<ActionResult<PagedResult<CustomerDto>>> GetPaged([FromQuery] CustomerQuery query, CancellationToken ct) =>
        Ok(await _customers.GetPagedAsync(query, ct));

    [HttpGet("{id:guid}")]
    [HasPermission(Permissions.Orders.Read)]
    public async Task<ActionResult<CustomerDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await _customers.GetByIdAsync(id, ct));

    [HttpPost]
    [HasPermission(Permissions.Orders.Write)]
    [ProducesResponseType(typeof(CustomerDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<CustomerDto>> Create(CreateCustomerRequest request, CancellationToken ct)
    {
        var customer = await _customers.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = customer.Id, version = "1" }, customer);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(Permissions.Orders.Write)]
    public async Task<ActionResult<CustomerDto>> Update(Guid id, UpdateCustomerRequest request, CancellationToken ct) =>
        Ok(await _customers.UpdateAsync(id, request, ct));

    [HttpDelete("{id:guid}")]
    [HasPermission(Permissions.Orders.Write)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await _customers.DeleteAsync(id, ct);
        return NoContent();
    }
}

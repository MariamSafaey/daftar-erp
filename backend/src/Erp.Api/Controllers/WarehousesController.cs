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
[Route("api/v{version:apiVersion}/warehouses")]
[Authorize]
[Produces("application/json")]
public class WarehousesController : ControllerBase
{
    private readonly IWarehouseService _warehouses;

    public WarehousesController(IWarehouseService warehouses) => _warehouses = warehouses;

    [HttpGet]
    [HasPermission(Permissions.Warehouses.Read)]
    public async Task<ActionResult<PagedResult<WarehouseDto>>> GetPaged([FromQuery] WarehouseQuery query, CancellationToken ct) =>
        Ok(await _warehouses.GetPagedAsync(query, ct));

    [HttpGet("{id:guid}")]
    [HasPermission(Permissions.Warehouses.Read)]
    public async Task<ActionResult<WarehouseDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await _warehouses.GetByIdAsync(id, ct));

    [HttpPost]
    [HasPermission(Permissions.Warehouses.Write)]
    [ProducesResponseType(typeof(WarehouseDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<WarehouseDto>> Create(CreateWarehouseRequest request, CancellationToken ct)
    {
        var warehouse = await _warehouses.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = warehouse.Id, version = "1" }, warehouse);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(Permissions.Warehouses.Write)]
    public async Task<ActionResult<WarehouseDto>> Update(Guid id, UpdateWarehouseRequest request, CancellationToken ct) =>
        Ok(await _warehouses.UpdateAsync(id, request, ct));

    [HttpDelete("{id:guid}")]
    [HasPermission(Permissions.Warehouses.Write)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await _warehouses.DeleteAsync(id, ct);
        return NoContent();
    }
}

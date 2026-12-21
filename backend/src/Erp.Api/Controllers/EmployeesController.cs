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
[Route("api/v{version:apiVersion}/employees")]
[Authorize]
[Produces("application/json")]
public class EmployeesController : ControllerBase
{
    private readonly IEmployeeService _employees;

    public EmployeesController(IEmployeeService employees) => _employees = employees;

    [HttpGet]
    [HasPermission(Permissions.Employees.Read)]
    public async Task<ActionResult<PagedResult<EmployeeDto>>> GetPaged([FromQuery] EmployeeQuery query, CancellationToken ct) =>
        Ok(await _employees.GetPagedAsync(query, ct));

    [HttpGet("{id:guid}")]
    [HasPermission(Permissions.Employees.Read)]
    public async Task<ActionResult<EmployeeDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await _employees.GetByIdAsync(id, ct));

    [HttpPost]
    [HasPermission(Permissions.Employees.Write)]
    [ProducesResponseType(typeof(EmployeeDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<EmployeeDto>> Create(CreateEmployeeRequest request, CancellationToken ct)
    {
        var employee = await _employees.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = employee.Id, version = "1" }, employee);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(Permissions.Employees.Write)]
    public async Task<ActionResult<EmployeeDto>> Update(Guid id, UpdateEmployeeRequest request, CancellationToken ct) =>
        Ok(await _employees.UpdateAsync(id, request, ct));

    [HttpDelete("{id:guid}")]
    [HasPermission(Permissions.Employees.Write)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await _employees.DeleteAsync(id, ct);
        return NoContent();
    }
}

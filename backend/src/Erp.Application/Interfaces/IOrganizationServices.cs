using Erp.Application.Common.Models;
using Erp.Application.DTOs.Organization;

namespace Erp.Application.Interfaces;

public interface IBranchService
{
    Task<PagedResult<BranchDto>> GetPagedAsync(BranchQuery query, CancellationToken ct = default);
    Task<BranchDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<BranchDto> CreateAsync(CreateBranchRequest request, CancellationToken ct = default);
    Task<BranchDto> UpdateAsync(Guid id, UpdateBranchRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IWarehouseService
{
    Task<PagedResult<WarehouseDto>> GetPagedAsync(WarehouseQuery query, CancellationToken ct = default);
    Task<WarehouseDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<WarehouseDto> CreateAsync(CreateWarehouseRequest request, CancellationToken ct = default);
    Task<WarehouseDto> UpdateAsync(Guid id, UpdateWarehouseRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IEmployeeService
{
    Task<PagedResult<EmployeeDto>> GetPagedAsync(EmployeeQuery query, CancellationToken ct = default);
    Task<EmployeeDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<EmployeeDto> CreateAsync(CreateEmployeeRequest request, CancellationToken ct = default);
    Task<EmployeeDto> UpdateAsync(Guid id, UpdateEmployeeRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

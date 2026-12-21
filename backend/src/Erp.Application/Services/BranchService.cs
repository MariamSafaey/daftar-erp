using System.Linq.Expressions;
using Erp.Application.Common.Extensions;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Models;
using Erp.Application.DTOs.Organization;
using Erp.Application.Interfaces;
using Erp.Domain.Entities;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Erp.Application.Services;

public class BranchService : IBranchService
{
    private static readonly Dictionary<string, Expression<Func<Branch, object>>> Sortable = new()
    {
        ["code"] = b => b.Code,
        ["name"] = b => b.Name,
        ["createdat"] = b => b.CreatedAt
    };

    private readonly IUnitOfWork _uow;
    private readonly ILogger<BranchService> _logger;

    public BranchService(IUnitOfWork uow, ILogger<BranchService> logger)
    {
        _uow = uow;
        _logger = logger;
    }

    public async Task<PagedResult<BranchDto>> GetPagedAsync(BranchQuery query, CancellationToken ct = default)
    {
        IQueryable<Branch> branches = _uow.Repository<Branch>().Query()
            .AsNoTracking()
            .Include(b => b.Warehouses)
            .Include(b => b.Employees);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            branches = branches.Where(b => b.Code.ToLower().Contains(term) || b.Name.ToLower().Contains(term));
        }

        if (query.IsActive.HasValue)
            branches = branches.Where(b => b.IsActive == query.IsActive.Value);

        branches = branches.ApplySort(query, Sortable, b => b.Name);

        return await branches.ToPagedResultAsync(query, b => new BranchDto(
            b.Id, b.Code, b.Name, b.Address, b.Phone, b.IsActive,
            b.Warehouses.Count(w => !w.IsDeleted), b.Employees.Count(e => !e.IsDeleted), b.CreatedAt,
            // The map reads one object per branch: where it is, how to reach it, when it is open, who runs it.
            new BranchProfileDto(b.Address, b.Phone, b.WorkingHours, b.ManagerName, b.Latitude, b.Longitude,
                b.Latitude != null && b.Longitude != null)), ct);
    }

    public async Task<BranchDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var branch = await _uow.Repository<Branch>().Query().AsNoTracking()
            .Include(b => b.Warehouses).Include(b => b.Employees)
            .FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException("Branch", id);

        return ToDto(branch);
    }

    public async Task<BranchDto> CreateAsync(CreateBranchRequest request, CancellationToken ct = default)
    {
        var code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        if (code.Length is < 2 or > 16)
            throw Validation(nameof(request.Code), "Branch code must be 2 to 16 characters.");

        if (string.IsNullOrWhiteSpace(request.Name))
            throw Validation(nameof(request.Name), "Branch name is required.");

        if (await _uow.Repository<Branch>().ExistsAsync(b => b.Code == code, ct))
            throw new ConflictException($"A branch with code '{code}' already exists.");

        var branch = new Branch
        {
            Code = code,
            Name = request.Name.Trim(),
            Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim(),
            Phone = BoundedPhone(request.Phone)
        };

        branch.SetProfileText(request.WorkingHours, request.ManagerName);
        branch.SetCoordinates(request.Latitude, request.Longitude);

        await _uow.Repository<Branch>().AddAsync(branch, ct);
        await _uow.SaveChangesAsync(ct);
        _logger.LogInformation("Branch {Code} created", code);

        return ToDto(branch);
    }

    public async Task<BranchDto> UpdateAsync(Guid id, UpdateBranchRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw Validation(nameof(request.Name), "Branch name is required.");

        var branch = await _uow.Repository<Branch>().Query()
            .Include(b => b.Warehouses).Include(b => b.Employees)
            .FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException("Branch", id);

        branch.Name = request.Name.Trim();
        branch.Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim();
        branch.Phone = BoundedPhone(request.Phone);
        branch.SetProfileText(request.WorkingHours, request.ManagerName);
        branch.SetCoordinates(request.Latitude, request.Longitude);
        branch.IsActive = request.IsActive;

        _uow.Repository<Branch>().Update(branch);
        await _uow.SaveChangesAsync(ct);
        return ToDto(branch);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var branch = await _uow.Repository<Branch>().GetByIdAsync(id, ct) ?? throw new NotFoundException("Branch", id);

        var warehouses = await _uow.Repository<Warehouse>().CountAsync(w => w.BranchId == id, ct);
        if (warehouses > 0)
            throw new ConflictException($"This branch still has {warehouses} warehouse(s). Move or delete them first.");

        var employees = await _uow.Repository<Employee>().CountAsync(e => e.BranchId == id, ct);
        if (employees > 0)
            throw new ConflictException($"This branch still has {employees} employee(s). Reassign them first.");

        _uow.Repository<Branch>().Remove(branch);
        await _uow.SaveChangesAsync(ct);
        _logger.LogInformation("Branch {BranchId} soft-deleted", id);
    }

    private static BranchDto ToDto(Branch branch) => new(
        branch.Id, branch.Code, branch.Name, branch.Address, branch.Phone, branch.IsActive,
        branch.Warehouses.Count(w => !w.IsDeleted), branch.Employees.Count(e => !e.IsDeleted), branch.CreatedAt,
        new BranchProfileDto(branch.Address, branch.Phone, branch.WorkingHours, branch.ManagerName,
            branch.Latitude, branch.Longitude, branch.HasCoordinates));

    /// <summary>The phone is free text (an extension, a mobile, two numbers), bounded by the column.</summary>
    private static string? BoundedPhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;

        var trimmed = phone.Trim();
        if (trimmed.Length > 32)
            throw Validation("phone", "A phone number cannot be longer than 32 characters.");

        return trimmed;
    }

    private static ValidationAppException Validation(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = new[] { message } });
}

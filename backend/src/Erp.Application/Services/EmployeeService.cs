using System.Linq.Expressions;
using AutoMapper;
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

public class EmployeeService : IEmployeeService
{
    private static readonly Dictionary<string, Expression<Func<Employee, object>>> Sortable = new()
    {
        ["employeenumber"] = e => e.EmployeeNumber,
        ["fullname"] = e => e.FullName,
        ["hiredate"] = e => e.HireDate,
        ["salary"] = e => e.Salary
    };

    private readonly IUnitOfWork _uow;
    private readonly IMapper _mapper;
    private readonly ILogger<EmployeeService> _logger;

    public EmployeeService(IUnitOfWork uow, IMapper mapper, ILogger<EmployeeService> logger)
    {
        _uow = uow;
        _mapper = mapper;
        _logger = logger;
    }

    public async Task<PagedResult<EmployeeDto>> GetPagedAsync(EmployeeQuery query, CancellationToken ct = default)
    {
        IQueryable<Employee> employees = _uow.Repository<Employee>().Query()
            .AsNoTracking().Include(e => e.Branch);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            employees = employees.Where(e => e.FullName.ToLower().Contains(term) || e.EmployeeNumber.ToLower().Contains(term));
        }

        if (query.BranchId.HasValue) employees = employees.Where(e => e.BranchId == query.BranchId.Value);
        if (!string.IsNullOrWhiteSpace(query.Position))
        {
            var position = query.Position.Trim();
            employees = employees.Where(e => e.Position == position);
        }
        if (query.IsActive.HasValue) employees = employees.Where(e => e.IsActive == query.IsActive.Value);

        employees = employees.ApplySort(query, Sortable, e => e.EmployeeNumber);
        return await employees.ToPagedResultAsync(query, e => _mapper.Map<EmployeeDto>(e), ct);
    }

    public async Task<EmployeeDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var employee = await _uow.Repository<Employee>().Query().AsNoTracking()
            .Include(e => e.Branch).FirstOrDefaultAsync(e => e.Id == id, ct)
            ?? throw new NotFoundException("Employee", id);

        return _mapper.Map<EmployeeDto>(employee);
    }

    public async Task<EmployeeDto> CreateAsync(CreateEmployeeRequest request, CancellationToken ct = default)
    {
        var number = (request.EmployeeNumber ?? string.Empty).Trim().ToUpperInvariant();
        if (number.Length is < 2 or > 32)
            throw Validation(nameof(request.EmployeeNumber), "Employee number must be 2 to 32 characters.");

        if (string.IsNullOrWhiteSpace(request.FullName))
            throw Validation(nameof(request.FullName), "Employee name is required.");

        if (request.Salary < 0)
            throw Validation(nameof(request.Salary), "Salary cannot be negative.");

        var branch = await _uow.Repository<Branch>().GetByIdAsync(request.BranchId, ct)
                     ?? throw Validation(nameof(request.BranchId), "The branch does not exist.");

        if (await _uow.Repository<Employee>().ExistsAsync(e => e.EmployeeNumber == number, ct))
            throw new ConflictException($"An employee with number '{number}' already exists.");

        if (request.UserId.HasValue && await _uow.Repository<Employee>().ExistsAsync(e => e.UserId == request.UserId, ct))
            throw new ConflictException("That login is already linked to another employee.");

        var employee = new Employee
        {
            EmployeeNumber = number,
            FullName = request.FullName.Trim(),
            BranchId = branch.Id,
            Branch = branch,
            UserId = request.UserId,
            Position = (request.Position ?? string.Empty).Trim(),
            HireDate = request.HireDate == default ? DateTime.UtcNow : request.HireDate,
            Salary = request.Salary
        };

        await _uow.Repository<Employee>().AddAsync(employee, ct);
        await _uow.SaveChangesAsync(ct);
        _logger.LogInformation("Employee {Number} created", number);

        return _mapper.Map<EmployeeDto>(employee);
    }

    public async Task<EmployeeDto> UpdateAsync(Guid id, UpdateEmployeeRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.FullName))
            throw Validation(nameof(request.FullName), "Employee name is required.");

        if (request.Salary < 0)
            throw Validation(nameof(request.Salary), "Salary cannot be negative.");

        var employee = await _uow.Repository<Employee>().Query()
            .Include(e => e.Branch).FirstOrDefaultAsync(e => e.Id == id, ct)
            ?? throw new NotFoundException("Employee", id);

        var branch = await _uow.Repository<Branch>().GetByIdAsync(request.BranchId, ct)
                     ?? throw Validation(nameof(request.BranchId), "The branch does not exist.");

        if (request.UserId.HasValue &&
            await _uow.Repository<Employee>().ExistsAsync(e => e.UserId == request.UserId && e.Id != id, ct))
            throw new ConflictException("That login is already linked to another employee.");

        employee.FullName = request.FullName.Trim();
        employee.BranchId = branch.Id;
        employee.Branch = branch;
        employee.Position = (request.Position ?? string.Empty).Trim();
        employee.HireDate = request.HireDate == default ? employee.HireDate : request.HireDate;
        employee.Salary = request.Salary;
        employee.IsActive = request.IsActive;
        employee.UserId = request.UserId;

        _uow.Repository<Employee>().Update(employee);
        await _uow.SaveChangesAsync(ct);
        return _mapper.Map<EmployeeDto>(employee);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var employee = await _uow.Repository<Employee>().GetByIdAsync(id, ct)
                       ?? throw new NotFoundException("Employee", id);

        _uow.Repository<Employee>().Remove(employee);
        await _uow.SaveChangesAsync(ct);
        _logger.LogInformation("Employee {EmployeeId} soft-deleted", id);
    }

    private static ValidationAppException Validation(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = new[] { message } });
}

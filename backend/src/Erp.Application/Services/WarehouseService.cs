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

public class WarehouseService : IWarehouseService
{
    private static readonly Dictionary<string, Expression<Func<Warehouse, object>>> Sortable = new()
    {
        ["code"] = w => w.Code,
        ["name"] = w => w.Name,
        ["createdat"] = w => w.CreatedAt
    };

    private readonly IUnitOfWork _uow;
    private readonly IMapper _mapper;
    private readonly ILogger<WarehouseService> _logger;

    public WarehouseService(IUnitOfWork uow, IMapper mapper, ILogger<WarehouseService> logger)
    {
        _uow = uow;
        _mapper = mapper;
        _logger = logger;
    }

    public async Task<PagedResult<WarehouseDto>> GetPagedAsync(WarehouseQuery query, CancellationToken ct = default)
    {
        IQueryable<Warehouse> warehouses = _uow.Repository<Warehouse>().Query()
            .AsNoTracking().Include(w => w.Branch);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            warehouses = warehouses.Where(w => w.Code.ToLower().Contains(term) || w.Name.ToLower().Contains(term));
        }

        if (query.BranchId.HasValue) warehouses = warehouses.Where(w => w.BranchId == query.BranchId.Value);
        if (query.IsActive.HasValue) warehouses = warehouses.Where(w => w.IsActive == query.IsActive.Value);

        warehouses = warehouses.ApplySort(query, Sortable, w => w.Name);
        return await warehouses.ToPagedResultAsync(query, w => _mapper.Map<WarehouseDto>(w), ct);
    }

    public async Task<WarehouseDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var warehouse = await _uow.Repository<Warehouse>().Query().AsNoTracking()
            .Include(w => w.Branch).FirstOrDefaultAsync(w => w.Id == id, ct)
            ?? throw new NotFoundException("Warehouse", id);

        return _mapper.Map<WarehouseDto>(warehouse);
    }

    public async Task<WarehouseDto> CreateAsync(CreateWarehouseRequest request, CancellationToken ct = default)
    {
        var code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        if (code.Length is < 2 or > 16)
            throw Validation(nameof(request.Code), "Warehouse code must be 2 to 16 characters.");

        if (string.IsNullOrWhiteSpace(request.Name))
            throw Validation(nameof(request.Name), "Warehouse name is required.");

        var branch = await _uow.Repository<Branch>().GetByIdAsync(request.BranchId, ct)
                     ?? throw new ValidationAppException(new Dictionary<string, string[]>
                     {
                         [nameof(request.BranchId)] = new[] { "The branch does not exist." }
                     });

        if (await _uow.Repository<Warehouse>().ExistsAsync(w => w.Code == code, ct))
            throw new ConflictException($"A warehouse with code '{code}' already exists.");

        var warehouse = new Warehouse { Code = code, Name = request.Name.Trim(), BranchId = branch.Id, Branch = branch };

        await _uow.Repository<Warehouse>().AddAsync(warehouse, ct);
        await _uow.SaveChangesAsync(ct);
        _logger.LogInformation("Warehouse {Code} created in branch {BranchId}", code, branch.Id);

        return _mapper.Map<WarehouseDto>(warehouse);
    }

    public async Task<WarehouseDto> UpdateAsync(Guid id, UpdateWarehouseRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw Validation(nameof(request.Name), "Warehouse name is required.");

        var warehouse = await _uow.Repository<Warehouse>().Query()
            .Include(w => w.Branch).FirstOrDefaultAsync(w => w.Id == id, ct)
            ?? throw new NotFoundException("Warehouse", id);

        var branch = await _uow.Repository<Branch>().GetByIdAsync(request.BranchId, ct)
                     ?? throw new ValidationAppException(new Dictionary<string, string[]>
                     {
                         [nameof(request.BranchId)] = new[] { "The branch does not exist." }
                     });

        warehouse.Name = request.Name.Trim();
        warehouse.BranchId = branch.Id;
        warehouse.Branch = branch;
        warehouse.IsActive = request.IsActive;

        _uow.Repository<Warehouse>().Update(warehouse);
        await _uow.SaveChangesAsync(ct);
        return _mapper.Map<WarehouseDto>(warehouse);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var warehouse = await _uow.Repository<Warehouse>().GetByIdAsync(id, ct)
                        ?? throw new NotFoundException("Warehouse", id);

        var withStock = await _uow.Repository<StockItem>().CountAsync(s => s.WarehouseId == id && s.Quantity > 0, ct);
        if (withStock > 0)
            throw new ConflictException($"{withStock} product(s) still hold stock in this warehouse. Transfer it out first.");

        _uow.Repository<Warehouse>().Remove(warehouse);
        await _uow.SaveChangesAsync(ct);
        _logger.LogInformation("Warehouse {WarehouseId} soft-deleted", id);
    }

    private static ValidationAppException Validation(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = new[] { message } });
}

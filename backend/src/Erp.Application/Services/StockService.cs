using System.Linq.Expressions;
using System.Globalization;
using System.Text.Json;
using Erp.Application.Common.Approvals;
using Erp.Application.Common.Caching;
using Erp.Application.Common.Extensions;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Models;
using Erp.Application.Common.Options;
using Erp.Application.DTOs.Catalog;
using Erp.Application.DTOs.Governance;
using Erp.Application.Interfaces;
using Erp.Domain.Approvals;
using Erp.Domain.Entities;
using Erp.Domain.Enums;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Application.Services;

public class StockService : IStockService
{
    private static readonly Dictionary<string, Expression<Func<StockItem, object>>> LevelSort = new()
    {
        ["quantity"] = s => s.Quantity,
        ["product"] = s => s.Product!.Name,
        ["warehouse"] = s => s.Warehouse!.Name
    };

    private static readonly Dictionary<string, Expression<Func<StockMovement, object>>> MovementSort = new()
    {
        ["occurredat"] = m => m.OccurredAt,
        ["quantity"] = m => m.Quantity
    };

    private readonly IUnitOfWork _uow;
    private readonly ICacheService _cache;
    private readonly IApprovalService _approvals;
    private readonly ICurrentUserService _currentUser;
    private readonly ApprovalOptions _approvalOptions;
    private readonly ILogger<StockService> _logger;

    public StockService(
        IUnitOfWork uow, ICacheService cache, IApprovalService approvals, ICurrentUserService currentUser,
        IOptions<ApprovalOptions> approvalOptions, ILogger<StockService> logger)
    {
        _uow = uow;
        _cache = cache;
        _approvals = approvals;
        _currentUser = currentUser;
        _approvalOptions = approvalOptions.Value;
        _logger = logger;
    }

    public async Task<PagedResult<StockLevelDto>> GetLevelsAsync(StockQuery query, CancellationToken ct = default)
    {
        IQueryable<StockItem> stock = _uow.Repository<StockItem>().Query()
            .AsNoTracking()
            .Include(s => s.Product)
            .Include(s => s.Warehouse);

        if (query.WarehouseId.HasValue) stock = stock.Where(s => s.WarehouseId == query.WarehouseId.Value);
        if (query.ProductId.HasValue) stock = stock.Where(s => s.ProductId == query.ProductId.Value);
        if (query.LowOnly == true) stock = stock.Where(s => s.Quantity <= s.Product!.ReorderLevel);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            stock = stock.Where(s => s.Product!.Sku.ToLower().Contains(term) || s.Product.Name.ToLower().Contains(term));
        }

        stock = stock.ApplySort(query, LevelSort, s => s.Product!.Sku);

        return await stock.ToPagedResultAsync(query, s => new StockLevelDto(
            s.ProductId, s.Product?.Sku ?? string.Empty, s.Product?.Name ?? string.Empty,
            s.WarehouseId, s.Warehouse?.Name ?? string.Empty, s.Quantity,
            s.Product?.ReorderLevel ?? 0, s.Quantity <= (s.Product?.ReorderLevel ?? 0)), ct);
    }

    public async Task<StockAdjustmentResult> AdjustAsync(AdjustStockRequest request, CancellationToken ct = default)
    {
        if (request.Quantity == 0)
            throw Validation(nameof(request.Quantity), "The adjustment quantity cannot be zero.");

        if (request.Type == StockMovementType.Transfer)
            throw Validation(nameof(request.Type), "Use POST /stock/transfers for a transfer between warehouses.");

        var product = await _uow.Repository<Product>().GetByIdAsync(request.ProductId, ct)
                      ?? throw Validation(nameof(request.ProductId), "The product does not exist.");

        var warehouse = await _uow.Repository<Warehouse>().GetByIdAsync(request.WarehouseId, ct)
                        ?? throw Validation(nameof(request.WarehouseId), "The warehouse does not exist.");

        // Inventory corrections above the configured threshold are queued for an approver instead of applied.
        if (request.Type == StockMovementType.Adjustment &&
            Math.Abs(request.Quantity) > _approvalOptions.StockAdjustmentThreshold)
        {
            var payload = JsonSerializer.Serialize(new StockAdjustmentPayload(
                product.Id, warehouse.Id, request.Quantity, request.Type,
                string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim(),
                string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim()));

            // The reason travels as a code plus the facts the sentence would have mentioned, so the interface
            // says it in Arabic instead of receiving "Adjustment of -70 on STA-1002 in CAI-W1" in English.
            // Comments carry only what the person wrote in the notes box.
            var approval = await _approvals.RequestAsync(
                nameof(StockItem), product.Id, "stock.adjust", payload,
                string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                _currentUser.UserId ?? throw new DomainException("A stock adjustment needs an authenticated user.", "no_actor"),
                ApprovalRequirement.NotRequired,
                new ApprovalDetails("stock.adjust.large_correction", new Dictionary<string, string?>
                {
                    ["quantity"] = request.Quantity.ToString(CultureInfo.InvariantCulture),
                    ["productSku"] = product.Sku,
                    ["warehouseCode"] = warehouse.Code,
                    ["movementType"] = request.Type.ToString(),
                    ["threshold"] = _approvalOptions.StockAdjustmentThreshold.ToString(CultureInfo.InvariantCulture)
                }),
                ct);

            _logger.LogInformation("Stock adjustment of {Quantity} on {Sku} queued for approval", request.Quantity, product.Sku);
            return new StockAdjustmentResult(false, null, approval);
        }

        var movement = await _uow.ExecuteInTransactionAsync(async token =>
        {
            var item = await LoadOrCreateAsync(product.Id, warehouse.Id, request.Quantity > 0, token);
            item.ApplyDelta(request.Quantity);
            _uow.Repository<StockItem>().Update(item);

            var entry = new StockMovement
            {
                ProductId = product.Id,
                Product = product,
                WarehouseId = warehouse.Id,
                Warehouse = warehouse,
                Quantity = request.Quantity,
                Type = request.Type,
                Reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim(),
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                OccurredAt = DateTime.UtcNow
            };

            await _uow.Repository<StockMovement>().AddAsync(entry, token);
            await _uow.SaveChangesAsync(token);
            return entry;
        }, ct);

        await InvalidateAsync(product.Id, warehouse.Id, ct);
        _logger.LogInformation("Stock {Type} of {Quantity} on {Sku} in {Warehouse}",
            request.Type, request.Quantity, product.Sku, warehouse.Code);

        return new StockAdjustmentResult(true, ToDto(movement, product, warehouse), null);
    }

    public async Task<IReadOnlyList<StockMovementDto>> TransferAsync(TransferStockRequest request, CancellationToken ct = default)
    {
        if (request.Quantity <= 0)
            throw Validation(nameof(request.Quantity), "The transfer quantity must be greater than zero.");

        if (request.FromWarehouseId == request.ToWarehouseId)
            throw Validation(nameof(request.ToWarehouseId), "Source and destination warehouses must differ.");

        var product = await _uow.Repository<Product>().GetByIdAsync(request.ProductId, ct)
                      ?? throw Validation(nameof(request.ProductId), "The product does not exist.");

        var from = await _uow.Repository<Warehouse>().GetByIdAsync(request.FromWarehouseId, ct)
                   ?? throw Validation(nameof(request.FromWarehouseId), "The source warehouse does not exist.");

        var to = await _uow.Repository<Warehouse>().GetByIdAsync(request.ToWarehouseId, ct)
                 ?? throw Validation(nameof(request.ToWarehouseId), "The destination warehouse does not exist.");

        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();

        var movements = await _uow.ExecuteInTransactionAsync(async token =>
        {
            var source = await LoadOrCreateAsync(product.Id, from.Id, create: false, token)
                         ?? throw new DomainException(
                             $"No stock record for {product.Sku} in {from.Code}.", "insufficient_stock");

            var destination = await LoadOrCreateAsync(product.Id, to.Id, create: true, token)!;

            source.ApplyDelta(-request.Quantity);
            destination.ApplyDelta(request.Quantity);

            _uow.Repository<StockItem>().Update(source);
            _uow.Repository<StockItem>().Update(destination);

            var now = DateTime.UtcNow;
            var outbound = new StockMovement
            {
                ProductId = product.Id, Product = product, WarehouseId = from.Id, Warehouse = from,
                Quantity = -request.Quantity, Type = StockMovementType.Transfer,
                Reference = to.Code, Notes = notes, OccurredAt = now
            };
            var inbound = new StockMovement
            {
                ProductId = product.Id, Product = product, WarehouseId = to.Id, Warehouse = to,
                Quantity = request.Quantity, Type = StockMovementType.Transfer,
                Reference = from.Code, Notes = notes, OccurredAt = now
            };

            await _uow.Repository<StockMovement>().AddRangeAsync(new[] { outbound, inbound }, token);
            await _uow.SaveChangesAsync(token);
            return new[] { outbound, inbound };
        }, ct);

        await InvalidateAsync(product.Id, from.Id, ct);
        await InvalidateAsync(product.Id, to.Id, ct);
        _logger.LogInformation("Transferred {Quantity} of {Sku} from {From} to {To}",
            request.Quantity, product.Sku, from.Code, to.Code);

        return movements.Select(m => ToDto(m, product, m.WarehouseId == from.Id ? from : to)).ToList();
    }

    public async Task<PagedResult<StockMovementDto>> GetMovementsAsync(StockMovementQuery query, CancellationToken ct = default)
    {
        IQueryable<StockMovement> movements = _uow.Repository<StockMovement>().Query()
            .AsNoTracking()
            .Include(m => m.Product)
            .Include(m => m.Warehouse);

        if (query.ProductId.HasValue) movements = movements.Where(m => m.ProductId == query.ProductId.Value);
        if (query.WarehouseId.HasValue) movements = movements.Where(m => m.WarehouseId == query.WarehouseId.Value);
        if (query.From.HasValue) movements = movements.Where(m => m.OccurredAt >= query.From.Value);
        if (query.To.HasValue) movements = movements.Where(m => m.OccurredAt <= query.To.Value);

        movements = string.IsNullOrWhiteSpace(query.SortBy)
            ? movements.OrderByDescending(m => m.OccurredAt)
            : movements.ApplySort(query, MovementSort, m => m.OccurredAt);

        return await movements.ToPagedResultAsync(query, m => ToDto(m, m.Product, m.Warehouse), ct);
    }

    private async Task<StockItem> LoadOrCreateAsync(Guid productId, Guid warehouseId, bool create, CancellationToken ct)
    {
        var item = await _uow.Repository<StockItem>().Query()
            .FirstOrDefaultAsync(s => s.ProductId == productId && s.WarehouseId == warehouseId, ct);

        if (item is not null) return item;

        if (!create)
            throw new DomainException("No stock record exists for that product in this warehouse.", "stock_not_found");

        item = new StockItem { ProductId = productId, WarehouseId = warehouseId, Quantity = 0 };
        await _uow.Repository<StockItem>().AddAsync(item, ct);
        return item;
    }

    private async Task InvalidateAsync(Guid productId, Guid warehouseId, CancellationToken ct)
    {
        await _cache.RemoveAsync(CacheKeys.StockByWarehouse(warehouseId), ct);
        await _cache.RemoveAsync(CacheKeys.Product(productId), ct);
    }

    private static StockMovementDto ToDto(StockMovement movement, Product? product, Warehouse? warehouse) => new(
        movement.Id, movement.ProductId, product?.Sku ?? string.Empty, product?.Name ?? string.Empty,
        movement.WarehouseId, warehouse?.Name ?? string.Empty, movement.Quantity, movement.Type.ToString(),
        movement.Reference, movement.Notes, movement.OccurredAt);

    private static ValidationAppException Validation(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = new[] { message } });
}

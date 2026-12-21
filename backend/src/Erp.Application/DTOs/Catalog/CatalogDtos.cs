using Erp.Application.Common.Models;
using Erp.Application.DTOs.Governance;
using Erp.Domain.Enums;

namespace Erp.Application.DTOs.Catalog;

public record CategoryDto(Guid Id, string Name, Guid? ParentId, string? ParentName, int ProductCount);

public record CreateCategoryRequest(string Name, Guid? ParentId);

public record UpdateCategoryRequest(string Name, Guid? ParentId);

public record ProductDto(
    Guid Id, string Sku, string Name, string? Description, Guid CategoryId, string CategoryName,
    decimal UnitPrice, decimal CostPrice, int ReorderLevel, bool IsActive, int TotalStock, DateTime CreatedAt);

public record CreateProductRequest(
    string Sku, string Name, string? Description, Guid CategoryId,
    decimal UnitPrice, decimal CostPrice, int ReorderLevel);

public record UpdateProductRequest(
    string Name, string? Description, Guid CategoryId,
    decimal UnitPrice, decimal CostPrice, int ReorderLevel, bool IsActive);

public class ProductQuery : PaginationParams
{
    public Guid? CategoryId { get; set; }
    public bool? IsActive { get; set; }
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }
}

public record ProductStockDto(
    Guid WarehouseId, string WarehouseName, int Quantity, int ReorderLevel, bool BelowReorderLevel);

public record StockLevelDto(
    Guid ProductId, string Sku, string ProductName, Guid WarehouseId, string WarehouseName,
    int Quantity, int ReorderLevel, bool BelowReorderLevel);

public class StockQuery : PaginationParams
{
    public Guid? WarehouseId { get; set; }
    public Guid? ProductId { get; set; }
    public bool? LowOnly { get; set; }
}

public record AdjustStockRequest(
    Guid ProductId, Guid WarehouseId, int Quantity, StockMovementType Type, string? Reference, string? Notes);

public record TransferStockRequest(Guid ProductId, Guid FromWarehouseId, Guid ToWarehouseId, int Quantity, string? Notes);

public record StockMovementDto(
    Guid Id, Guid ProductId, string Sku, string ProductName, Guid WarehouseId, string WarehouseName,
    int Quantity, string Type, string? Reference, string? Notes, DateTime OccurredAt);

public class StockMovementQuery : PaginationParams
{
    public Guid? ProductId { get; set; }
    public Guid? WarehouseId { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
}

/// <summary>Either the adjustment was applied, or it was queued for approval.</summary>
public record StockAdjustmentResult(bool Applied, StockMovementDto? Movement, ApprovalDto? Approval);

using Erp.Domain.Enums;

namespace Erp.Domain.Entities;

public class StockMovement : Common.BaseEntity
{
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }
    public int Quantity { get; set; }
    public StockMovementType Type { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
    public Guid? PerformedByUserId { get; set; }
}

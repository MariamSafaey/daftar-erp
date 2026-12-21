namespace Erp.Domain.Entities;

public class StockItem : Common.BaseEntity
{
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public Guid WarehouseId { get; set; }
    public Warehouse? Warehouse { get; set; }
    public int Quantity { get; set; }
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    /// <summary>Applies a signed delta, refusing to take stock below zero.</summary>
    public void ApplyDelta(int delta)
    {
        var next = Quantity + delta;
        if (next < 0)
            throw new Exceptions.DomainException(
                $"Insufficient stock: available {Quantity}, requested {Math.Abs(delta)}.", "insufficient_stock");

        Quantity = next;
    }
}

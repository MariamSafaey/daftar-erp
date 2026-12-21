namespace Erp.Domain.Entities;

public class Product : Common.BaseEntity
{
    public string Sku { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public Guid CategoryId { get; set; }
    public Category? Category { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal CostPrice { get; set; }
    public int ReorderLevel { get; set; }
    public bool IsActive { get; set; } = true;
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public ICollection<StockItem> StockItems { get; set; } = new List<StockItem>();

    public void SetPrices(decimal unitPrice, decimal costPrice)
    {
        if (unitPrice < 0 || costPrice < 0)
            throw new Exceptions.DomainException("Prices cannot be negative.", "invalid_price");

        UnitPrice = unitPrice;
        CostPrice = costPrice;
    }
}

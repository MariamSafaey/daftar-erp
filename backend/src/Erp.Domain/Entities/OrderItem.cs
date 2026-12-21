namespace Erp.Domain.Entities;

public class OrderItem : Common.BaseEntity
{
    public Guid OrderId { get; set; }
    public Order? Order { get; set; }
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }

    /// <summary>Snapshot of the line total; the unit price is frozen when the line is created.</summary>
    public decimal LineTotal => decimal.Round(Quantity * UnitPrice, 2);
}

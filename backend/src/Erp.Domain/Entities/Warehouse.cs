namespace Erp.Domain.Entities;

public class Warehouse : Common.BaseEntity
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public Guid BranchId { get; set; }
    public Branch? Branch { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<StockItem> StockItems { get; set; } = new List<StockItem>();
}

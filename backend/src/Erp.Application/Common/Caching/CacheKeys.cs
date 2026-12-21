namespace Erp.Application.Common.Caching;

/// <summary>
/// Every cache key in one place. List pages are versioned instead of enumerated, so a write never
/// needs KEYS or SCAN against Redis.
/// </summary>
public static class CacheKeys
{
    public static string Product(Guid id) => $"erp:v1:products:{id}";
    public static string ProductListVersion => "erp:v1:products:ver";
    public static string ProductList(string filterHash, int version) => $"erp:v1:products:list:{filterHash}:v{version}";
    public static string CategoriesAll => "erp:v1:categories:all";
    public static string StockByWarehouse(Guid warehouseId) => $"erp:v1:stock:{warehouseId}";
    public static string UserPermissions(Guid userId) => $"erp:v1:perms:{userId}";
    public static string ReportsVersion => "erp:v1:report:ver";
    public static string SalesSummary(DateOnly from, DateOnly to, Guid? branchId, int version) =>
        $"erp:v1:report:sales:{from:yyyyMMdd}:{to:yyyyMMdd}:{branchId?.ToString() ?? "all"}:v{version}";
}

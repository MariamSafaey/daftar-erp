using Erp.Application.Common.Models;
using Erp.Application.DTOs.Catalog;

namespace Erp.Application.Interfaces;

public interface ICategoryService
{
    Task<IReadOnlyList<CategoryDto>> GetAllAsync(CancellationToken ct = default);
    Task<CategoryDto> CreateAsync(CreateCategoryRequest request, CancellationToken ct = default);
    Task<CategoryDto> UpdateAsync(Guid id, UpdateCategoryRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public interface IProductService
{
    Task<PagedResult<ProductDto>> GetPagedAsync(ProductQuery query, CancellationToken ct = default);
    Task<ProductDto> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<ProductDto> CreateAsync(CreateProductRequest request, CancellationToken ct = default);
    Task<ProductDto> UpdateAsync(Guid id, UpdateProductRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<ProductStockDto>> GetStockAsync(Guid productId, CancellationToken ct = default);
}

public interface IStockService
{
    Task<PagedResult<StockLevelDto>> GetLevelsAsync(StockQuery query, CancellationToken ct = default);
    Task<StockAdjustmentResult> AdjustAsync(AdjustStockRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<StockMovementDto>> TransferAsync(TransferStockRequest request, CancellationToken ct = default);
    Task<PagedResult<StockMovementDto>> GetMovementsAsync(StockMovementQuery query, CancellationToken ct = default);
}

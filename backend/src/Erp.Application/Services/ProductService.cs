using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using AutoMapper;
using Erp.Application.Common.Caching;
using Erp.Application.Common.Extensions;
using Erp.Application.Common.Interfaces;
using Erp.Application.Common.Models;
using Erp.Application.DTOs.Catalog;
using Erp.Application.Interfaces;
using Erp.Domain.Entities;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Erp.Application.Services;

public class ProductService : IProductService
{
    private static readonly Dictionary<string, Expression<Func<Product, object>>> Sortable = new()
    {
        ["sku"] = p => p.Sku,
        ["name"] = p => p.Name,
        ["unitprice"] = p => p.UnitPrice,
        ["createdat"] = p => p.CreatedAt
    };

    private static readonly TimeSpan DetailTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ListTtl = TimeSpan.FromMinutes(5);

    private readonly IUnitOfWork _uow;
    private readonly IMapper _mapper;
    private readonly ICacheService _cache;
    private readonly ILogger<ProductService> _logger;

    public ProductService(IUnitOfWork uow, IMapper mapper, ICacheService cache, ILogger<ProductService> logger)
    {
        _uow = uow;
        _mapper = mapper;
        _cache = cache;
        _logger = logger;
    }

    public async Task<PagedResult<ProductDto>> GetPagedAsync(ProductQuery query, CancellationToken ct = default)
    {
        var version = await _cache.GetAsync<int?>(CacheKeys.ProductListVersion, ct) ?? 0;
        var key = CacheKeys.ProductList(FilterHash(query), version);

        return await _cache.GetOrSetAsync(key, token => LoadPageAsync(query, token), ListTtl, ct);
    }

    private async Task<PagedResult<ProductDto>> LoadPageAsync(ProductQuery query, CancellationToken ct)
    {
        IQueryable<Product> products = _uow.Repository<Product>().Query()
            .AsNoTracking()
            .Include(p => p.Category)
            .Include(p => p.StockItems);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            products = products.Where(p => p.Sku.ToLower().Contains(term) || p.Name.ToLower().Contains(term));
        }

        if (query.CategoryId.HasValue) products = products.Where(p => p.CategoryId == query.CategoryId.Value);
        if (query.IsActive.HasValue) products = products.Where(p => p.IsActive == query.IsActive.Value);
        if (query.MinPrice.HasValue) products = products.Where(p => p.UnitPrice >= query.MinPrice.Value);
        if (query.MaxPrice.HasValue) products = products.Where(p => p.UnitPrice <= query.MaxPrice.Value);

        products = products.ApplySort(query, Sortable, p => p.Sku);
        return await products.ToPagedResultAsync(query, p => _mapper.Map<ProductDto>(p), ct);
    }

    public async Task<ProductDto> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        await _cache.GetOrSetAsync(CacheKeys.Product(id), token => LoadByIdAsync(id, token), DetailTtl, ct);

    private async Task<ProductDto> LoadByIdAsync(Guid id, CancellationToken ct)
    {
        var product = await _uow.Repository<Product>().Query().AsNoTracking()
            .Include(p => p.Category).Include(p => p.StockItems)
            .FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException("Product", id);

        return _mapper.Map<ProductDto>(product);
    }

    public async Task<ProductDto> CreateAsync(CreateProductRequest request, CancellationToken ct = default)
    {
        var sku = (request.Sku ?? string.Empty).Trim().ToUpperInvariant();
        if (sku.Length is < 3 or > 32)
            throw Validation(nameof(request.Sku), "SKU must be 3 to 32 characters.");

        if (string.IsNullOrWhiteSpace(request.Name))
            throw Validation(nameof(request.Name), "Product name is required.");

        if (request.UnitPrice < 0 || request.CostPrice < 0)
            throw Validation(nameof(request.UnitPrice), "Prices cannot be negative.");

        var category = await _uow.Repository<Category>().GetByIdAsync(request.CategoryId, ct)
                       ?? throw Validation(nameof(request.CategoryId), "The category does not exist.");

        if (await _uow.Repository<Product>().ExistsAsync(p => p.Sku == sku, ct))
            throw new ConflictException($"A product with SKU '{sku}' already exists.");

        var product = new Product
        {
            Sku = sku,
            Name = request.Name.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            CategoryId = category.Id,
            Category = category,
            ReorderLevel = Math.Max(0, request.ReorderLevel)
        };
        product.SetPrices(request.UnitPrice, request.CostPrice);

        await _uow.Repository<Product>().AddAsync(product, ct);
        await _uow.SaveChangesAsync(ct);
        await BumpListVersionAsync(ct);

        _logger.LogInformation("Product {Sku} created", sku);
        return _mapper.Map<ProductDto>(product);
    }

    public async Task<ProductDto> UpdateAsync(Guid id, UpdateProductRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw Validation(nameof(request.Name), "Product name is required.");

        if (request.UnitPrice < 0 || request.CostPrice < 0)
            throw Validation(nameof(request.UnitPrice), "Prices cannot be negative.");

        var product = await _uow.Repository<Product>().Query()
            .Include(p => p.Category).Include(p => p.StockItems)
            .FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException("Product", id);

        var category = await _uow.Repository<Category>().GetByIdAsync(request.CategoryId, ct)
                       ?? throw Validation(nameof(request.CategoryId), "The category does not exist.");

        product.Name = request.Name.Trim();
        product.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        product.CategoryId = category.Id;
        product.Category = category;
        product.ReorderLevel = Math.Max(0, request.ReorderLevel);
        product.IsActive = request.IsActive;
        product.SetPrices(request.UnitPrice, request.CostPrice);

        _uow.Repository<Product>().Update(product);
        await _uow.SaveChangesAsync(ct);

        await _cache.RemoveAsync(CacheKeys.Product(id), ct);
        await BumpListVersionAsync(ct);

        return _mapper.Map<ProductDto>(product);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var product = await _uow.Repository<Product>().GetByIdAsync(id, ct)
                      ?? throw new NotFoundException("Product", id);

        var inStock = await _uow.Repository<StockItem>().CountAsync(s => s.ProductId == id && s.Quantity > 0, ct);
        if (inStock > 0)
            throw new ConflictException($"This product still holds stock in {inStock} warehouse(s). Clear it first.");

        _uow.Repository<Product>().Remove(product);
        await _uow.SaveChangesAsync(ct);

        await _cache.RemoveAsync(CacheKeys.Product(id), ct);
        await BumpListVersionAsync(ct);
        _logger.LogInformation("Product {ProductId} soft-deleted", id);
    }

    public async Task<IReadOnlyList<ProductStockDto>> GetStockAsync(Guid productId, CancellationToken ct = default)
    {
        var product = await _uow.Repository<Product>().GetByIdAsync(productId, ct)
                      ?? throw new NotFoundException("Product", productId);

        var stock = await _uow.Repository<StockItem>().Query().AsNoTracking()
            .Include(s => s.Warehouse)
            .Where(s => s.ProductId == productId)
            .OrderBy(s => s.Warehouse!.Name)
            .ToListAsync(ct);

        return stock.Select(s => new ProductStockDto(
            s.WarehouseId, s.Warehouse?.Name ?? string.Empty, s.Quantity, product.ReorderLevel,
            s.Quantity <= product.ReorderLevel)).ToList();
    }

    private async Task BumpListVersionAsync(CancellationToken ct)
    {
        var version = await _cache.GetAsync<int?>(CacheKeys.ProductListVersion, ct) ?? 0;
        await _cache.SetAsync(CacheKeys.ProductListVersion, version + 1, TimeSpan.FromDays(7), ct);
    }

    private static string FilterHash(ProductQuery query)
    {
        var raw = string.Join('|', query.Search, query.CategoryId, query.IsActive, query.MinPrice,
            query.MaxPrice, query.Page, query.PageSize, query.SortBy, query.SortDir);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    private static ValidationAppException Validation(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = new[] { message } });
}

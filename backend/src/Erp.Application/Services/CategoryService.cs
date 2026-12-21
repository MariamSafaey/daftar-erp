using Erp.Application.Common.Caching;
using Erp.Application.Common.Interfaces;
using Erp.Application.DTOs.Catalog;
using Erp.Application.Interfaces;
using Erp.Domain.Entities;
using Erp.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Erp.Application.Services;

public class CategoryService : ICategoryService
{
    private readonly IUnitOfWork _uow;
    private readonly ICacheService _cache;
    private readonly ILogger<CategoryService> _logger;

    public CategoryService(IUnitOfWork uow, ICacheService cache, ILogger<CategoryService> logger)
    {
        _uow = uow;
        _cache = cache;
        _logger = logger;
    }

    public async Task<IReadOnlyList<CategoryDto>> GetAllAsync(CancellationToken ct = default) =>
        await _cache.GetOrSetAsync(CacheKeys.CategoriesAll, LoadAllAsync, TimeSpan.FromMinutes(30), ct);

    private async Task<IReadOnlyList<CategoryDto>> LoadAllAsync(CancellationToken ct)
    {
        var categories = await _uow.Repository<Category>().Query().AsNoTracking()
            .Include(c => c.Parent)
            .Include(c => c.Products)
            .OrderBy(c => c.Name)
            .ToListAsync(ct);

        return categories.Select(c => new CategoryDto(
            c.Id, c.Name, c.ParentId, c.Parent?.Name, c.Products.Count(p => !p.IsDeleted))).ToList();
    }

    public async Task<CategoryDto> CreateAsync(CreateCategoryRequest request, CancellationToken ct = default)
    {
        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length < 2)
            throw Validation(nameof(request.Name), "Category name is required.");

        if (request.ParentId.HasValue &&
            await _uow.Repository<Category>().GetByIdAsync(request.ParentId.Value, ct) is null)
            throw Validation(nameof(request.ParentId), "The parent category does not exist.");

        if (await _uow.Repository<Category>().ExistsAsync(c => c.Name == name && c.ParentId == request.ParentId, ct))
            throw new ConflictException($"A category named '{name}' already exists at this level.");

        var category = new Category { Name = name, ParentId = request.ParentId };
        await _uow.Repository<Category>().AddAsync(category, ct);
        await _uow.SaveChangesAsync(ct);

        await InvalidateAsync(ct);
        _logger.LogInformation("Category {Name} created", name);

        return new CategoryDto(category.Id, category.Name, category.ParentId, null, 0);
    }

    public async Task<CategoryDto> UpdateAsync(Guid id, UpdateCategoryRequest request, CancellationToken ct = default)
    {
        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length < 2)
            throw Validation(nameof(request.Name), "Category name is required.");

        if (request.ParentId == id)
            throw Validation(nameof(request.ParentId), "A category cannot be its own parent.");

        var category = await _uow.Repository<Category>().Query()
            .Include(c => c.Products).Include(c => c.Parent)
            .FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException("Category", id);

        if (request.ParentId.HasValue &&
            await _uow.Repository<Category>().GetByIdAsync(request.ParentId.Value, ct) is null)
            throw Validation(nameof(request.ParentId), "The parent category does not exist.");

        if (await _uow.Repository<Category>().ExistsAsync(
                c => c.Name == name && c.ParentId == request.ParentId && c.Id != id, ct))
            throw new ConflictException($"A category named '{name}' already exists at this level.");

        category.Name = name;
        category.ParentId = request.ParentId;

        _uow.Repository<Category>().Update(category);
        await _uow.SaveChangesAsync(ct);
        await InvalidateAsync(ct);

        return new CategoryDto(category.Id, category.Name, category.ParentId, category.Parent?.Name,
            category.Products.Count(p => !p.IsDeleted));
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var category = await _uow.Repository<Category>().GetByIdAsync(id, ct)
                       ?? throw new NotFoundException("Category", id);

        var products = await _uow.Repository<Product>().CountAsync(p => p.CategoryId == id, ct);
        if (products > 0)
            throw new ConflictException($"This category still holds {products} product(s). Move them first.");

        var children = await _uow.Repository<Category>().CountAsync(c => c.ParentId == id, ct);
        if (children > 0)
            throw new ConflictException($"This category has {children} sub-category(ies). Delete them first.");

        _uow.Repository<Category>().Remove(category);
        await _uow.SaveChangesAsync(ct);
        await InvalidateAsync(ct);
        _logger.LogInformation("Category {CategoryId} soft-deleted", id);
    }

    private async Task InvalidateAsync(CancellationToken ct)
    {
        await _cache.RemoveAsync(CacheKeys.CategoriesAll, ct);
        var version = await _cache.GetAsync<int?>(CacheKeys.ProductListVersion, ct) ?? 0;
        await _cache.SetAsync(CacheKeys.ProductListVersion, version + 1, TimeSpan.FromDays(7), ct);
    }

    private static ValidationAppException Validation(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = new[] { message } });
}

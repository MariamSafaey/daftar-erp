using AutoMapper;
using Erp.Application.DTOs.Catalog;
using Erp.Application.DTOs.Organization;
using Erp.Domain.Entities;

namespace Erp.Application.Mapping;

/// <summary>
/// Entity to DTO maps. Records have a single positional constructor plus a compiler-generated copy
/// constructor, so each map states its construction explicitly instead of relying on inference.
/// </summary>
public class MappingProfile : Profile
{
    public MappingProfile()
    {
        CreateMap<Warehouse, WarehouseDto>()
            .ConstructUsing(s => new WarehouseDto(
                s.Id, s.Code, s.Name, s.BranchId,
                s.Branch != null ? s.Branch.Name : string.Empty, s.IsActive, s.CreatedAt));

        CreateMap<Employee, EmployeeDto>()
            .ConstructUsing(s => new EmployeeDto(
                s.Id, s.EmployeeNumber, s.FullName, s.BranchId,
                s.Branch != null ? s.Branch.Name : string.Empty, s.UserId,
                s.Position, s.HireDate, s.Salary, s.IsActive));

        CreateMap<Category, CategoryDto>()
            .ConstructUsing(s => new CategoryDto(
                s.Id, s.Name, s.ParentId,
                s.Parent != null ? s.Parent.Name : null,
                s.Products.Count(p => !p.IsDeleted)));

        CreateMap<Product, ProductDto>()
            .ConstructUsing(s => new ProductDto(
                s.Id, s.Sku, s.Name, s.Description, s.CategoryId,
                s.Category != null ? s.Category.Name : string.Empty,
                s.UnitPrice, s.CostPrice, s.ReorderLevel, s.IsActive,
                s.StockItems.Sum(si => si.Quantity), s.CreatedAt));
    }
}

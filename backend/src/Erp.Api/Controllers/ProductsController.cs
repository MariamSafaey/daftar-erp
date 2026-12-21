using Asp.Versioning;
using Erp.Api.Security;
using Erp.Application.Common.Models;
using Erp.Application.Common.Security;
using Erp.Application.DTOs.Catalog;
using Erp.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Erp.Api.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/products")]
[Authorize]
[Produces("application/json")]
public class ProductsController : ControllerBase
{
    private readonly IProductService _products;

    public ProductsController(IProductService products) => _products = products;

    [HttpGet]
    [HasPermission(Permissions.Products.Read)]
    public async Task<ActionResult<PagedResult<ProductDto>>> GetPaged([FromQuery] ProductQuery query, CancellationToken ct) =>
        Ok(await _products.GetPagedAsync(query, ct));

    [HttpGet("{id:guid}")]
    [HasPermission(Permissions.Products.Read)]
    public async Task<ActionResult<ProductDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await _products.GetByIdAsync(id, ct));

    [HttpPost]
    [HasPermission(Permissions.Products.Write)]
    [EnableRateLimiting("write")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<ProductDto>> Create(CreateProductRequest request, CancellationToken ct)
    {
        var product = await _products.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = product.Id, version = "1" }, product);
    }

    [HttpPut("{id:guid}")]
    [HasPermission(Permissions.Products.Write)]
    [EnableRateLimiting("write")]
    public async Task<ActionResult<ProductDto>> Update(Guid id, UpdateProductRequest request, CancellationToken ct) =>
        Ok(await _products.UpdateAsync(id, request, ct));

    [HttpDelete("{id:guid}")]
    [HasPermission(Permissions.Products.Write)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await _products.DeleteAsync(id, ct);
        return NoContent();
    }

    [HttpGet("{id:guid}/stock")]
    [HasPermission(Permissions.Stock.Read)]
    public async Task<ActionResult<IReadOnlyList<ProductStockDto>>> GetStock(Guid id, CancellationToken ct) =>
        Ok(await _products.GetStockAsync(id, ct));
}

using EcomAPI.Api.DTOs;
using EcomAPI.Api.Models;
using EcomAPI.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EcomAPI.Api.Controllers;

[ApiController]
[Route("api/v1/products")]
[Produces("application/json")]
public class ProductsController : ControllerBase
{
    private readonly IProductService _productService;

    public ProductsController(IProductService productService)
    {
        _productService = productService;
    }

    /// <summary>List products with search, category, price range, stock filter, sorting, and pagination.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<ProductDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetProducts(
        [FromQuery] string? search,
        [FromQuery] string? category,
        [FromQuery] decimal? minPrice,
        [FromQuery] decimal? maxPrice,
        [FromQuery] bool? inStock,
        [FromQuery] string? sortBy = "newest",
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 12,
        CancellationToken ct = default)
    {
        var query = new ProductQueryParams(search, category, minPrice, maxPrice, inStock, sortBy, page, pageSize);
        var result = await _productService.GetProductsAsync(query, ct);
        return Ok(new ApiResponse<PagedResult<ProductDto>>(true, result));
    }

    /// <summary>Get distinct active product categories with counts and price ranges.</summary>
    [HttpGet("categories")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<CategorySummaryDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetCategories(CancellationToken ct)
    {
        var categories = await _productService.GetCategoriesAsync(ct);
        return Ok(new ApiResponse<IReadOnlyList<CategorySummaryDto>>(true, categories));
    }

    /// <summary>Get a single product by UUID or slug.</summary>
    [HttpGet("{idOrSlug}")]
    [ProducesResponseType(typeof(ApiResponse<ProductDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetProduct(string idOrSlug, CancellationToken ct)
    {
        var product = await _productService.GetByIdOrSlugAsync(idOrSlug, ct);
        return Ok(new ApiResponse<ProductDto>(true, product));
    }

    /// <summary>Create a new product in the catalog (Admin only).</summary>
    [Authorize(Roles = nameof(UserRole.Admin))]
    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<ProductDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CreateProduct([FromBody] CreateProductRequest request, CancellationToken ct)
    {
        var created = await _productService.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetProduct), new { idOrSlug = created.Id }, new ApiResponse<ProductDto>(true, created));
    }

    /// <summary>Update an existing product's details or inventory stock (Admin only).</summary>
    [Authorize(Roles = nameof(UserRole.Admin))]
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<ProductDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateProduct(Guid id, [FromBody] UpdateProductRequest request, CancellationToken ct)
    {
        var updated = await _productService.UpdateAsync(id, request, ct);
        return Ok(new ApiResponse<ProductDto>(true, updated));
    }

    /// <summary>Deactivate (soft-delete) a product from the catalog (Admin only).</summary>
    [Authorize(Roles = nameof(UserRole.Admin))]
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteProduct(Guid id, CancellationToken ct)
    {
        await _productService.DeleteAsync(id, ct);
        return Ok(new ApiResponse<object>(true, new { deleted = true, id }));
    }
}

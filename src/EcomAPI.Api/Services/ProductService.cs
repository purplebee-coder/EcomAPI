using System.Text.RegularExpressions;
using EcomAPI.Api.Data;
using EcomAPI.Api.DTOs;
using EcomAPI.Api.Middleware;
using EcomAPI.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace EcomAPI.Api.Services;

public interface IProductService
{
    Task<PagedResult<ProductDto>> GetProductsAsync(ProductQueryParams query, CancellationToken ct = default);
    Task<ProductDto> GetByIdOrSlugAsync(string idOrSlug, CancellationToken ct = default);
    Task<IReadOnlyList<CategorySummaryDto>> GetCategoriesAsync(CancellationToken ct = default);
    Task<ProductDto> CreateAsync(CreateProductRequest request, CancellationToken ct = default);
    Task<ProductDto> UpdateAsync(Guid id, UpdateProductRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

public class ProductService : IProductService
{
    private readonly AppDbContext _db;

    public ProductService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<PagedResult<ProductDto>> GetProductsAsync(ProductQueryParams query, CancellationToken ct = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 50);

        var q = _db.Products.AsNoTracking().AsQueryable();

        if (!query.IncludeInactive)
        {
            q = q.Where(p => p.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLower();
            q = q.Where(p =>
                p.Name.ToLower().Contains(term) ||
                p.Description.ToLower().Contains(term) ||
                p.Sku.ToLower().Contains(term) ||
                p.Category.ToLower().Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(query.Category))
        {
            var cat = query.Category.Trim().ToLower();
            q = q.Where(p => p.Category.ToLower() == cat);
        }

        if (query.MinPrice.HasValue)
        {
            q = q.Where(p => p.Price >= query.MinPrice.Value);
        }

        if (query.MaxPrice.HasValue)
        {
            q = q.Where(p => p.Price <= query.MaxPrice.Value);
        }

        if (query.InStock == true)
        {
            q = q.Where(p => p.Stock > 0);
        }

        // SQLite cannot translate decimal OrderBy directly in some EF versions without client/double cast;
        // Price cast to double ensures clean SQL sorting in SQLite.
        q = (query.SortBy?.ToLowerInvariant()) switch
        {
            "price_asc" => q.OrderBy(p => (double)p.Price),
            "price_desc" => q.OrderByDescending(p => (double)p.Price),
            "rating" => q.OrderByDescending(p => p.Rating),
            "name" => q.OrderBy(p => p.Name),
            _ => q.OrderByDescending(p => p.CreatedAt)
        };

        var totalCount = await q.CountAsync(ct);
        var items = await q
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => MapProduct(p))
            .ToListAsync(ct);

        var totalPages = (int)Math.Ceiling(totalCount / (double)pageSize);
        return new PagedResult<ProductDto>(items, page, pageSize, totalCount, totalPages);
    }

    public async Task<ProductDto> GetByIdOrSlugAsync(string idOrSlug, CancellationToken ct = default)
    {
        Product? product;
        if (Guid.TryParse(idOrSlug, out var id))
        {
            product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        }
        else
        {
            var slug = idOrSlug.Trim().ToLowerInvariant();
            product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Slug == slug, ct);
        }

        if (product is null)
        {
            throw new NotFoundException("PRODUCT_NOT_FOUND", $"Product '{idOrSlug}' was not found.");
        }

        return MapProduct(product);
    }

    public async Task<IReadOnlyList<CategorySummaryDto>> GetCategoriesAsync(CancellationToken ct = default)
    {
        var products = await _db.Products
            .AsNoTracking()
            .Where(p => p.IsActive)
            .ToListAsync(ct);

        return products
            .GroupBy(p => p.Category)
            .Select(g => new CategorySummaryDto(
                g.Key,
                g.Count(),
                g.Min(x => x.Price),
                g.Max(x => x.Price)))
            .OrderBy(c => c.Category)
            .ToList();
    }

    public async Task<ProductDto> CreateAsync(CreateProductRequest request, CancellationToken ct = default)
    {
        var sku = request.Sku.Trim().ToUpperInvariant();
        if (await _db.Products.AnyAsync(p => p.Sku == sku, ct))
        {
            throw new ConflictException("DUPLICATE_SKU", $"A product with SKU '{sku}' already exists.");
        }

        var baseSlug = Slugify(request.Name);
        var slug = baseSlug;
        if (await _db.Products.AnyAsync(p => p.Slug == slug, ct))
        {
            slug = $"{baseSlug}-{Guid.NewGuid().ToString("N")[..6]}";
        }

        var product = new Product
        {
            Sku = sku,
            Name = request.Name.Trim(),
            Slug = slug,
            Description = request.Description.Trim(),
            Category = request.Category.Trim(),
            Price = decimal.Round(request.Price, 2),
            Currency = request.Currency.Trim().ToUpperInvariant(),
            Stock = request.Stock,
            ImageUrl = request.ImageUrl,
            IsActive = true
        };

        _db.Products.Add(product);
        await _db.SaveChangesAsync(ct);
        return MapProduct(product);
    }

    public async Task<ProductDto> UpdateAsync(Guid id, UpdateProductRequest request, CancellationToken ct = default)
    {
        var product = await _db.Products.FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new NotFoundException("PRODUCT_NOT_FOUND", $"Product '{id}' was not found.");

        if (!string.IsNullOrWhiteSpace(request.Name))
        {
            product.Name = request.Name.Trim();
        }
        if (!string.IsNullOrWhiteSpace(request.Description))
        {
            product.Description = request.Description.Trim();
        }
        if (!string.IsNullOrWhiteSpace(request.Category))
        {
            product.Category = request.Category.Trim();
        }
        if (request.Price.HasValue)
        {
            product.Price = decimal.Round(request.Price.Value, 2);
        }
        if (request.Stock.HasValue)
        {
            product.Stock = request.Stock.Value;
        }
        if (request.ImageUrl is not null)
        {
            product.ImageUrl = request.ImageUrl;
        }
        if (request.IsActive.HasValue)
        {
            product.IsActive = request.IsActive.Value;
        }

        product.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return MapProduct(product);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var product = await _db.Products.FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new NotFoundException("PRODUCT_NOT_FOUND", $"Product '{id}' was not found.");

        product.IsActive = false;
        product.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    private static string Slugify(string value)
    {
        var lower = value.Trim().ToLowerInvariant();
        var cleaned = Regex.Replace(lower, @"[^a-z0-9\s-]", "");
        return Regex.Replace(cleaned, @"[\s-]+", "-").Trim('-');
    }

    private static ProductDto MapProduct(Product p) =>
        new(
            p.Id,
            p.Sku,
            p.Name,
            p.Slug,
            p.Description,
            p.Category,
            p.Price,
            p.Currency,
            p.Stock,
            p.Rating,
            p.ImageUrl,
            p.IsActive,
            p.CreatedAt,
            p.UpdatedAt);
}

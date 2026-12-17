using System.Net;
using System.Net.Http.Json;
using EcomAPI.Api.DTOs;
using EcomAPI.Tests.Infrastructure;

namespace EcomAPI.Tests;

public class ProductsTests : IClassFixture<EcomApiFactory>
{
    private readonly EcomApiFactory _factory;

    public ProductsTests(EcomApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task List_Filter_Sort_And_Categories_Work()
    {
        using var client = _factory.CreateClient();

        var listResp = await client.GetAsync("/api/v1/products?category=Audio&sortBy=price_asc&page=1&pageSize=10");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        var paged = (await EcomApiFactory.ReadEnvelopeAsync<PagedResult<ProductDto>>(listResp))!.Data!;
        Assert.True(paged.TotalCount >= 2);
        Assert.All(paged.Items, p => Assert.Equal("Audio", p.Category));
        Assert.True(paged.Items[0].Price <= paged.Items[^1].Price);

        var searchResp = await client.GetAsync("/api/v1/products?search=Keychron&minPrice=100&maxPrice=300&inStock=true");
        var searched = (await EcomApiFactory.ReadEnvelopeAsync<PagedResult<ProductDto>>(searchResp))!.Data!;
        Assert.Contains(searched.Items, p => p.Sku == "KEY-MEC-002");

        var catsResp = await client.GetAsync("/api/v1/products/categories");
        Assert.Equal(HttpStatusCode.OK, catsResp.StatusCode);
        var cats = (await EcomApiFactory.ReadEnvelopeAsync<List<CategorySummaryDto>>(catsResp))!.Data!;
        Assert.Contains(cats, c => c.Category == "Audio" && c.ProductCount >= 2);
    }

    [Fact]
    public async Task GetByIdOrSlug_Returns_Product_Or_404()
    {
        using var client = _factory.CreateClient();

        var byId = await client.GetAsync("/api/v1/products/aaaa0001-0000-0000-0000-000000000001");
        Assert.Equal(HttpStatusCode.OK, byId.StatusCode);
        var p1 = (await EcomApiFactory.ReadEnvelopeAsync<ProductDto>(byId))!.Data!;

        var bySlug = await client.GetAsync($"/api/v1/products/{p1.Slug}");
        Assert.Equal(HttpStatusCode.OK, bySlug.StatusCode);
        var p2 = (await EcomApiFactory.ReadEnvelopeAsync<ProductDto>(bySlug))!.Data!;
        Assert.Equal(p1.Id, p2.Id);

        var missing = await client.GetAsync("/api/v1/products/does-not-exist-slug");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        var err = await EcomApiFactory.ReadEnvelopeAsync<object>(missing);
        Assert.Equal("PRODUCT_NOT_FOUND", err?.Error?.Code);
    }

    [Fact]
    public async Task Admin_Can_Create_Update_And_SoftDelete_Product()
    {
        using var client = _factory.CreateClient();
        await _factory.LoginAsAdminAsync(client);

        var sku = $"TEST-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var createResp = await client.PostAsJsonAsync("/api/v1/products",
            new CreateProductRequest(sku, "Studio Condenser Mic", "Broadcast XLR & USB-C microphone", "Audio", 149.50m, 15));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = (await EcomApiFactory.ReadEnvelopeAsync<ProductDto>(createResp))!.Data!;
        Assert.Equal(sku, created.Sku);
        Assert.Equal("studio-condenser-mic", created.Slug);

        // Duplicate SKU -> 409 Conflict
        var dupSku = await client.PostAsJsonAsync("/api/v1/products",
            new CreateProductRequest(sku, "Duplicate Mic", "Should fail conflict", "Audio", 99.00m, 5));
        Assert.Equal(HttpStatusCode.Conflict, dupSku.StatusCode);

        // Update price & stock
        var updateResp = await client.PutAsJsonAsync($"/api/v1/products/{created.Id}",
            new UpdateProductRequest(null, null, null, 139.00m, 20, null, null));
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        var updated = (await EcomApiFactory.ReadEnvelopeAsync<ProductDto>(updateResp))!.Data!;
        Assert.Equal(139.00m, updated.Price);
        Assert.Equal(20, updated.Stock);

        // Soft delete -> hidden from default listing
        var deleteResp = await client.DeleteAsync($"/api/v1/products/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, deleteResp.StatusCode);

        var listResp = await client.GetAsync($"/api/v1/products?search={sku}");
        var paged = (await EcomApiFactory.ReadEnvelopeAsync<PagedResult<ProductDto>>(listResp))!.Data!;
        Assert.DoesNotContain(paged.Items, p => p.Id == created.Id);
    }
}

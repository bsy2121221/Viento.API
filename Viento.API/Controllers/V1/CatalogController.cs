using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Models.Catalog;
using Viento.Services.Catalog;

namespace Viento.API.Controllers.V1;

/// <summary>
/// Public catalogue: category tree, product search with filters and facets, product page, shops, and current
/// price/stock of variants for the cart. Only live products of approved sellers in active categories are shown.
/// </summary>
[Route(ApiRoutes.V1)]
[AllowAnonymous]
public sealed class CatalogController(IStorefrontService storefront) : ApiControllerBase
{
    /// <summary>Active categories as a flat list in display order (use parentId / depth to build the tree).</summary>
    [HttpGet("categories")]
    [ResponseCache(Duration = 60, Location = ResponseCacheLocation.Any)]
    [ProducesResponseType<IReadOnlyList<CategoryResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Categories(CancellationToken cancellationToken) =>
        Ok(await storefront.GetCategoriesAsync(cancellationToken));

    /// <summary>Attributes (with values) that apply to a category, including those inherited from parent categories.</summary>
    [HttpGet("categories/{id:int}/attributes")]
    [ProducesResponseType<IReadOnlyList<CategoryAttributeResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CategoryAttributes(int id, CancellationToken cancellationToken) =>
        FromResult(await storefront.GetCategoryAttributesAsync(id, cancellationToken));

    /// <summary>Active brands (for the product form and filters).</summary>
    [HttpGet("brands")]
    [ProducesResponseType<IReadOnlyList<BrandResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Brands([FromQuery] string? search, CancellationToken cancellationToken) =>
        Ok(await storefront.GetBrandsAsync(search, cancellationToken));

    /// <summary>Search and listing with filters, sort, paging and facet counts.</summary>
    /// <remarks>
    /// Examples: <c>?q=sealer</c>, <c>?category=women-ethnic&amp;values=4,24&amp;sort=price_asc</c>,
    /// <c>?seller=viento-official&amp;inStock=true</c>. <c>values</c> are attribute value ids from the facets.
    /// </remarks>
    [HttpGet("products")]
    [ProducesResponseType<ProductSearchResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Search([FromQuery] ProductSearchQuery query, CancellationToken cancellationToken) =>
        FromResult(await storefront.SearchAsync(query, cancellationToken));

    /// <summary>Product page by slug, with variants, options, photos, specs and highlights.</summary>
    [HttpGet("products/{slug}")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Product(string slug, CancellationToken cancellationToken) =>
        FromResult(await storefront.GetProductAsync(slug, cancellationToken));

    /// <summary>Current price and availability of variants (cart). Example: <c>?ids=1&amp;ids=2</c>. Up to 100 ids.</summary>
    [HttpGet("variants")]
    [ProducesResponseType<IReadOnlyList<VariantLookupResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Variants([FromQuery] long[] ids, CancellationToken cancellationToken) =>
        Ok(await storefront.GetVariantsAsync(ids, cancellationToken));

    /// <summary>Approved shops, official store first.</summary>
    [HttpGet("sellers")]
    [ProducesResponseType<IReadOnlyList<PublicSellerResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Sellers([FromQuery] int top = 24, CancellationToken cancellationToken = default) =>
        Ok(await storefront.GetSellersAsync(top, cancellationToken));

    /// <summary>Public shop profile. Its products: GET products?seller={slug}.</summary>
    [HttpGet("sellers/{slug}")]
    [ProducesResponseType<PublicSellerResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Seller(string slug, CancellationToken cancellationToken) =>
        FromResult(await storefront.GetSellerAsync(slug, cancellationToken));
}

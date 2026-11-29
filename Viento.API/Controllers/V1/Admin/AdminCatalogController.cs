using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Catalog;
using Viento.Models.Common;
using Viento.Services.Catalog;

namespace Viento.API.Controllers.V1.Admin;

/// <summary>Category tree, brands and attributes. Requires an admin with the <c>catalog.manage</c> permission.</summary>
[Route(ApiRoutes.V1 + "/admin")]
[Authorize(Policy = Policies.CatalogManage)]
public sealed class AdminCatalogController(ICatalogAdminService catalog, ICurrentUser currentUser) : ApiControllerBase
{
    /// <summary>Every category including hidden ones, with product counts.</summary>
    [HttpGet("categories")]
    [ProducesResponseType<IReadOnlyList<CategoryResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Categories(CancellationToken cancellationToken) =>
        Ok(await catalog.ListCategoriesAsync(cancellationToken));

    /// <summary>Adds a category (top level when parentId is empty; at most 3 levels).</summary>
    [HttpPost("categories")]
    [ProducesResponseType<CategoryResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateCategory([FromBody] SaveCategoryRequest request, CancellationToken cancellationToken) =>
        FromResult(await catalog.SaveCategoryAsync(null, request, AdminId, cancellationToken));

    /// <summary>Updates or moves a category. Set isActive = false to hide it (and its products) from the store.</summary>
    [HttpPut("categories/{id:int}")]
    [ProducesResponseType<CategoryResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateCategory(int id, [FromBody] SaveCategoryRequest request, CancellationToken cancellationToken) =>
        FromResult(await catalog.SaveCategoryAsync(id, request, AdminId, cancellationToken));

    /// <summary>Attributes of the category, including inherited ones (inheritedFromCategoryId set).</summary>
    [HttpGet("categories/{id:int}/attributes")]
    [ProducesResponseType<IReadOnlyList<CategoryAttributeResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CategoryAttributes(int id, CancellationToken cancellationToken) =>
        FromResult(await catalog.GetCategoryAttributesAsync(id, cancellationToken));

    /// <summary>Replaces the attributes mapped directly to the category. Sub-categories inherit them.</summary>
    [HttpPut("categories/{id:int}/attributes")]
    [ProducesResponseType<IReadOnlyList<CategoryAttributeResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SetCategoryAttributes(int id, [FromBody] SetCategoryAttributesRequest request, CancellationToken cancellationToken) =>
        FromResult(await catalog.SetCategoryAttributesAsync(id, request, AdminId, cancellationToken));

    [HttpGet("brands")]
    [ProducesResponseType<IReadOnlyList<BrandResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Brands([FromQuery] string? search, CancellationToken cancellationToken) =>
        Ok(await catalog.ListBrandsAsync(search, cancellationToken));

    [HttpPost("brands")]
    [ProducesResponseType<BrandResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateBrand([FromBody] SaveBrandRequest request, CancellationToken cancellationToken) =>
        FromResult(await catalog.SaveBrandAsync(null, request, AdminId, cancellationToken));

    [HttpPut("brands/{id:int}")]
    [ProducesResponseType<BrandResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateBrand(int id, [FromBody] SaveBrandRequest request, CancellationToken cancellationToken) =>
        FromResult(await catalog.SaveBrandAsync(id, request, AdminId, cancellationToken));

    /// <summary>Every attribute with all its values (including retired ones).</summary>
    [HttpGet("attributes")]
    [ProducesResponseType<IReadOnlyList<AttributeResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Attributes(CancellationToken cancellationToken) =>
        Ok(await catalog.ListAttributesAsync(cancellationToken));

    [HttpPost("attributes")]
    [ProducesResponseType<AttributeResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateAttribute([FromBody] SaveAttributeRequest request, CancellationToken cancellationToken) =>
        FromResult(await catalog.SaveAttributeAsync(null, request, AdminId, cancellationToken));

    [HttpPut("attributes/{id:int}")]
    [ProducesResponseType<AttributeResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateAttribute(int id, [FromBody] SaveAttributeRequest request, CancellationToken cancellationToken) =>
        FromResult(await catalog.SaveAttributeAsync(id, request, AdminId, cancellationToken));

    /// <summary>Adds a value to an attribute. Returns the attribute with all values.</summary>
    [HttpPost("attributes/{id:int}/values")]
    [ProducesResponseType<AttributeResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateValue(int id, [FromBody] SaveAttributeValueRequest request, CancellationToken cancellationToken) =>
        FromResult(await catalog.SaveAttributeValueAsync(id, null, request, AdminId, cancellationToken));

    /// <summary>Updates a value. Set isActive = false to retire it (products keep it, new ones cannot use it).</summary>
    [HttpPut("attributes/{id:int}/values/{valueId:int}")]
    [ProducesResponseType<AttributeResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateValue(int id, int valueId, [FromBody] SaveAttributeValueRequest request, CancellationToken cancellationToken) =>
        FromResult(await catalog.SaveAttributeValueAsync(id, valueId, request, AdminId, cancellationToken));

    private long AdminId => currentUser.RequiredUserId;
}

/// <summary>
/// Product moderation. Requires an admin with the <c>catalog.approve</c> permission.
/// Flow: pending → approve / reject (reason); live ↔ disable (reason) / reinstate. The seller gets an SMS for each.
/// </summary>
[Route(ApiRoutes.V1 + "/admin/products")]
[Authorize(Policy = Policies.CatalogApprove)]
public sealed class AdminProductsController(IProductModerationService moderation, ICurrentUser currentUser) : ApiControllerBase
{
    /// <summary>Paged list across sellers. Filters: status, sellerId, categoryId, search. The pending queue is oldest first.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<ProductListItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] AdminProductListQuery query, CancellationToken cancellationToken) =>
        Ok(await moderation.ListAsync(query, cancellationToken));

    [HttpGet("counts")]
    [ProducesResponseType<IReadOnlyDictionary<ProductStatus, int>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Counts(CancellationToken cancellationToken) =>
        Ok(await moderation.GetStatusCountsAsync(cancellationToken));

    [HttpGet("{id:long}")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(long id, CancellationToken cancellationToken) =>
        FromResult(await moderation.GetAsync(id, cancellationToken));

    [HttpPost("{id:long}/approve")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Approve(long id, [FromBody] ProductStatusRequest? request, CancellationToken cancellationToken) =>
        Apply(id, ProductAction.Approve, request, cancellationToken);

    /// <summary><c>reason</c> is required and shown to the seller.</summary>
    [HttpPost("{id:long}/reject")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Reject(long id, [FromBody] ProductStatusRequest request, CancellationToken cancellationToken) =>
        Apply(id, ProductAction.Reject, request, cancellationToken);

    /// <summary>Takes a live product off the store. <c>reason</c> is required.</summary>
    [HttpPost("{id:long}/disable")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Disable(long id, [FromBody] ProductStatusRequest request, CancellationToken cancellationToken) =>
        Apply(id, ProductAction.Disable, request, cancellationToken);

    [HttpPost("{id:long}/reinstate")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    public Task<IActionResult> Reinstate(long id, [FromBody] ProductStatusRequest? request, CancellationToken cancellationToken) =>
        Apply(id, ProductAction.Reinstate, request, cancellationToken);

    /// <summary>Featured products appear in the home page sections.</summary>
    [HttpPut("{id:long}/featured")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SetFeatured(long id, [FromBody] SetFeaturedRequest request, CancellationToken cancellationToken) =>
        FromResult(await moderation.SetFeaturedAsync(id, request.IsFeatured, currentUser.RequiredUserId, cancellationToken));

    private async Task<IActionResult> Apply(long id, ProductAction action, ProductStatusRequest? request, CancellationToken cancellationToken) =>
        FromResult(await moderation.ApplyAsync(id, action, request ?? new ProductStatusRequest(), currentUser.RequiredUserId, cancellationToken));
}

/// <summary>Stock across all sellers (read only). Requires the <c>catalog.approve</c> permission.</summary>
[Route(ApiRoutes.V1 + "/admin/inventory")]
[Authorize(Policy = Policies.CatalogApprove)]
public sealed class AdminInventoryController(IInventoryService inventory) : ApiControllerBase
{
    /// <summary>Stock per variant. filter: low or out; sellerId to narrow to one seller.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<StockItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] StockListQuery query, CancellationToken cancellationToken) =>
        Ok(await inventory.ListAllAsync(query, cancellationToken));

    [HttpGet("summary")]
    [ProducesResponseType<StockSummaryResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Summary(CancellationToken cancellationToken) =>
        Ok(await inventory.GetSummaryAsync(cancellationToken));
}

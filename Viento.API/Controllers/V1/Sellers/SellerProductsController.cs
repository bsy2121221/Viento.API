using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Catalog;
using Viento.Models.Common;
using Viento.Services.Catalog;
using Viento.Services.Sellers;

namespace Viento.API.Controllers.V1.Sellers;

/// <summary>
/// The approved seller's own products. Flow: create (draft) → add photos → submit → admin approves → live.
/// Editing a live product sends it back for review (the official store is approved automatically). Stock is set per
/// variant in the same form, or in bulk via seller/inventory. The seller is always the signed-in user.
/// </summary>
[Route(ApiRoutes.V1 + "/seller/products")]
[Authorize(Policy = Policies.ApprovedSeller)]
public sealed class SellerProductsController(ICurrentUser currentUser, ISellerProductService products) : ApiControllerBase
{
    private const long MaxUploadBytes = 6 * 1024 * 1024;

    /// <summary>Upload body for POST seller/products/{id}/images.</summary>
    public sealed class UploadImageForm
    {
        /// <summary>JPG, PNG or WebP, up to 5 MB.</summary>
        [Required]
        public IFormFile File { get; init; } = null!;

        /// <summary>Optional colour (attribute value id) the photo shows.</summary>
        public int? AttributeValueId { get; init; }
    }

    /// <summary>Paged list. Filters: status, categoryId, search (name, code, SKU), lowStock. sortBy: updatedAt, createdAt, name, price, stock.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<ProductListItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] SellerProductListQuery query, CancellationToken cancellationToken) =>
        FromResult(await products.ListAsync(UserId, query, cancellationToken));

    /// <summary>Number of products in each status, for the filter tabs.</summary>
    [HttpGet("counts")]
    [ProducesResponseType<IReadOnlyDictionary<ProductStatus, int>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Counts(CancellationToken cancellationToken) =>
        FromResult(await products.GetStatusCountsAsync(UserId, cancellationToken));

    [HttpGet("{id:long}")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(long id, CancellationToken cancellationToken) =>
        FromResult(await products.GetAsync(UserId, id, cancellationToken));

    /// <summary>Creates a draft product with its variants (and their opening stock).</summary>
    [HttpPost]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromBody] SaveProductRequest request, CancellationToken cancellationToken) =>
        CreatedFromResult(await products.CreateAsync(UserId, request, cancellationToken), nameof(Get), p => new { id = p.Id });

    /// <summary>Replaces the product's details, variants, specs and highlights. Send variant ids to keep existing variants.</summary>
    [HttpPut("{id:long}")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update(long id, [FromBody] SaveProductRequest request, CancellationToken cancellationToken) =>
        FromResult(await products.UpdateAsync(UserId, id, request, cancellationToken));

    /// <summary>Deletes a product that is not live (pause it first).</summary>
    [HttpDelete("{id:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken) =>
        FromResult(await products.DeleteAsync(UserId, id, cancellationToken));

    /// <summary>Draft or rejected → sent for approval. Needs at least one photo and every required detail.</summary>
    [HttpPost("{id:long}/submit")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Submit(long id, CancellationToken cancellationToken) =>
        FromResult(await products.SubmitAsync(UserId, id, cancellationToken));

    /// <summary>Live → paused (hidden from the store).</summary>
    [HttpPost("{id:long}/pause")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Pause(long id, CancellationToken cancellationToken) =>
        FromResult(await products.ChangeVisibilityAsync(UserId, id, ProductAction.Pause, cancellationToken));

    /// <summary>Paused → live again (only for products approved before).</summary>
    [HttpPost("{id:long}/resume")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Resume(long id, CancellationToken cancellationToken) =>
        FromResult(await products.ChangeVisibilityAsync(UserId, id, ProductAction.Resume, cancellationToken));

    /// <summary>Pending → draft (take it back from the review queue to change it).</summary>
    [HttpPost("{id:long}/withdraw")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Withdraw(long id, CancellationToken cancellationToken) =>
        FromResult(await products.ChangeVisibilityAsync(UserId, id, ProductAction.Withdraw, cancellationToken));

    /// <summary>Adds a photo (up to 10). A new photo on a live product sends it back for review.</summary>
    [HttpPost("{id:long}/images")]
    [RequestSizeLimit(MaxUploadBytes)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AddImage(long id, [FromForm] UploadImageForm form, CancellationToken cancellationToken)
    {
        await using var stream = form.File.OpenReadStream();
        return FromResult(await products.AddImageAsync(UserId, id, new UploadedFile(stream, form.File.FileName, form.File.Length),
            form.AttributeValueId, cancellationToken));
    }

    [HttpDelete("{id:long}/images/{imageId:long}")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteImage(long id, long imageId, CancellationToken cancellationToken) =>
        FromResult(await products.DeleteImageAsync(UserId, id, imageId, cancellationToken));

    /// <summary>New photo order; the first photo is the main one.</summary>
    [HttpPut("{id:long}/images/order")]
    [ProducesResponseType<ProductDetailResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ReorderImages(long id, [FromBody] ReorderImagesRequest request, CancellationToken cancellationToken) =>
        FromResult(await products.ReorderImagesAsync(UserId, id, request, cancellationToken));

    private long UserId => currentUser.RequiredUserId;
}

/// <summary>The approved seller's stock and prices per variant.</summary>
[Route(ApiRoutes.V1 + "/seller/inventory")]
[Authorize(Policy = Policies.ApprovedSeller)]
public sealed class SellerInventoryController(ICurrentUser currentUser, IInventoryService inventory) : ApiControllerBase
{
    /// <summary>Stock per variant. filter: low or out. sortBy: available (default), name, sku, updatedAt.</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<StockItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] StockListQuery query, CancellationToken cancellationToken) =>
        FromResult(await inventory.ListForSellerAsync(currentUser.RequiredUserId, query, cancellationToken));

    /// <summary>Variants tracked, low and out of stock, units available.</summary>
    [HttpGet("summary")]
    [ProducesResponseType<StockSummaryResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Summary(CancellationToken cancellationToken) =>
        FromResult(await inventory.GetSellerSummaryAsync(currentUser.RequiredUserId, cancellationToken));

    /// <summary>Bulk update of stock (absolute quantities), alert levels and prices. Price changes need no approval.</summary>
    [HttpPut]
    [ProducesResponseType<StockSummaryResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Update([FromBody] InventoryUpdateRequest request, CancellationToken cancellationToken) =>
        FromResult(await inventory.UpdateAsync(currentUser.RequiredUserId, request, cancellationToken));
}

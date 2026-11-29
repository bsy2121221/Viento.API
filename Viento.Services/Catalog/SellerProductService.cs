using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Catalog;
using Viento.Models.Common;
using Viento.Models.Sellers;
using Viento.Services.Infrastructure.Storage;
using Viento.Services.People;
using Viento.Services.Sellers;

namespace Viento.Services.Catalog;

/// <summary>
/// The signed-in seller's own products. The seller is always resolved from the user id in the token; another seller's
/// product is reported as "not found". Endpoints using this service require the ApprovedSeller policy.
/// </summary>
public interface ISellerProductService
{
    Task<Result<PagedResult<ProductListItemResponse>>> ListAsync(long userId, SellerProductListQuery query, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyDictionary<ProductStatus, int>>> GetStatusCountsAsync(long userId, CancellationToken cancellationToken = default);
    Task<Result<ProductDetailResponse>> GetAsync(long userId, long productId, CancellationToken cancellationToken = default);
    Task<Result<ProductDetailResponse>> CreateAsync(long userId, SaveProductRequest request, CancellationToken cancellationToken = default);
    Task<Result<ProductDetailResponse>> UpdateAsync(long userId, long productId, SaveProductRequest request, CancellationToken cancellationToken = default);
    Task<Result> DeleteAsync(long userId, long productId, CancellationToken cancellationToken = default);
    Task<Result<ProductDetailResponse>> SubmitAsync(long userId, long productId, CancellationToken cancellationToken = default);

    /// <param name="action">Pause, Resume or Withdraw.</param>
    Task<Result<ProductDetailResponse>> ChangeVisibilityAsync(long userId, long productId, ProductAction action, CancellationToken cancellationToken = default);

    Task<Result<ProductDetailResponse>> AddImageAsync(long userId, long productId, UploadedFile file, int? attributeValueId,
        CancellationToken cancellationToken = default);
    Task<Result<ProductDetailResponse>> DeleteImageAsync(long userId, long productId, long imageId, CancellationToken cancellationToken = default);
    Task<Result<ProductDetailResponse>> ReorderImagesAsync(long userId, long productId, ReorderImagesRequest request, CancellationToken cancellationToken = default);
}

internal sealed class SellerProductService(
    ISellerRepository sellers,
    IProductRepository products,
    IInventoryRepository inventory,
    ICategoryCache categories,
    IFileStorage storage,
    IUnitOfWork unitOfWork,
    IOptions<CatalogOptions> options,
    ILogger<SellerProductService> logger) : ISellerProductService
{
    private readonly CatalogOptions _options = options.Value;

    private static readonly Error NotApproved =
        Error.Forbidden("Catalog.SellerNotApproved", "Your seller account must be approved before you can list products.");
    private static readonly Error ProductNotFound = Error.NotFound("Catalog.ProductNotFound", "Product not found.");

    public async Task<Result<PagedResult<ProductListItemResponse>>> ListAsync(long userId, SellerProductListQuery query,
        CancellationToken cancellationToken = default)
    {
        var seller = await SellerAsync(userId, cancellationToken);
        if (seller is null) return NotApproved;

        var page = await products.ListAsync(seller.Id, query.Status, query.CategoryId, query.Search, query.LowStock, query, cancellationToken);
        return new PagedResult<ProductListItemResponse>(page.Items.Select(CatalogMapper.ToListItem).ToList(), page.TotalCount, page.PageNumber,
            page.PageSize);
    }

    public async Task<Result<IReadOnlyDictionary<ProductStatus, int>>> GetStatusCountsAsync(long userId, CancellationToken cancellationToken = default)
    {
        var seller = await SellerAsync(userId, cancellationToken);
        if (seller is null) return NotApproved;
        var counts = await products.GetStatusCountsAsync(seller.Id, cancellationToken);
        return Result.Success<IReadOnlyDictionary<ProductStatus, int>>(counts.ToDictionary(c => c.Status, c => c.Count));
    }

    public async Task<Result<ProductDetailResponse>> GetAsync(long userId, long productId, CancellationToken cancellationToken = default)
    {
        var seller = await SellerAsync(userId, cancellationToken);
        if (seller is null) return NotApproved;
        return await LoadAsync(seller.Id, productId, cancellationToken);
    }

    public Task<Result<ProductDetailResponse>> CreateAsync(long userId, SaveProductRequest request, CancellationToken cancellationToken = default) =>
        SaveAsync(userId, null, request, cancellationToken);

    public Task<Result<ProductDetailResponse>> UpdateAsync(long userId, long productId, SaveProductRequest request, CancellationToken cancellationToken = default) =>
        SaveAsync(userId, productId, request, cancellationToken);

    public async Task<Result> DeleteAsync(long userId, long productId, CancellationToken cancellationToken = default)
    {
        var seller = await SellerAsync(userId, cancellationToken);
        if (seller is null) return NotApproved;
        // Photos stay in storage: past orders may still show them.
        await products.DeleteAsync(seller.Id, productId, userId, cancellationToken);
        logger.LogInformation("Seller {SellerCode} deleted product {ProductId}.", seller.SellerCode, productId);
        return Result.Success();
    }

    public async Task<Result<ProductDetailResponse>> SubmitAsync(long userId, long productId, CancellationToken cancellationToken = default)
    {
        var seller = await SellerAsync(userId, cancellationToken);
        if (seller is null) return NotApproved;

        var status = await products.SubmitAsync(seller.Id, productId, autoApprove: seller.IsOfficialStore, userId, cancellationToken);
        logger.LogInformation("Seller {SellerCode} submitted product {ProductId}; status is now {Status}.", seller.SellerCode, productId, status);
        return await LoadAsync(seller.Id, productId, cancellationToken);
    }

    public async Task<Result<ProductDetailResponse>> ChangeVisibilityAsync(long userId, long productId, ProductAction action,
        CancellationToken cancellationToken = default)
    {
        var target = action switch
        {
            ProductAction.Pause => ProductStatus.Paused,
            ProductAction.Resume => ProductStatus.Live,
            ProductAction.Withdraw => ProductStatus.Draft,
            _ => (ProductStatus?)null,
        };
        if (target is null) return Error.Validation("Catalog.InvalidAction", "This action is not available to sellers.");

        var seller = await SellerAsync(userId, cancellationToken);
        if (seller is null) return NotApproved;

        await products.ChangeStatusAsync(productId, seller.Id, target.Value, null, null, userId, cancellationToken);
        return await LoadAsync(seller.Id, productId, cancellationToken);
    }

    public async Task<Result<ProductDetailResponse>> AddImageAsync(long userId, long productId, UploadedFile file, int? attributeValueId,
        CancellationToken cancellationToken = default)
    {
        var seller = await SellerAsync(userId, cancellationToken);
        if (seller is null) return NotApproved;

        var current = await products.GetAsync(productId, null, seller.Id, publicOnly: false, cancellationToken);
        if (current is null) return ProductNotFound;
        if (current.Images.Count >= 10) return Error.Validation("Catalog.TooManyImages", "A product can have at most 10 photos.");

        var maxMb = _options.MaxImageBytes / (1024 * 1024);
        if (file.Length <= 0) return Error.Validation("Catalog.EmptyFile", "The file is empty.");
        if (file.Length > _options.MaxImageBytes) return Error.Validation("Catalog.FileTooLarge", $"The photo is too large. The limit is {maxMb} MB.");

        using var buffer = new MemoryStream((int)file.Length);
        await file.Content.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length > _options.MaxImageBytes) return Error.Validation("Catalog.FileTooLarge", $"The photo is too large. The limit is {maxMb} MB.");

        var bytes = buffer.ToArray();
        var contentType = UploadInspector.Sniff(bytes.AsSpan(0, Math.Min(bytes.Length, 16)));
        if (contentType is null or UploadInspector.Pdf)
            return Error.Validation("Catalog.InvalidImage", "Upload a JPG, PNG or WebP photo.");

        await using var stream = new MemoryStream(bytes);
        var stored = await storage.SaveAsync(stream, "photo" + UploadInspector.Extension(contentType), contentType,
            $"products/{current.Product.ProductCode.ToLowerInvariant()}", FileVisibility.Public, cancellationToken);
        try
        {
            await products.AddImageAsync(seller.Id, productId,
                new ProductImageWrite(stored.Key, stored.PublicUrl!, current.Product.Name, attributeValueId, stored.SizeBytes),
                autoApprove: seller.IsOfficialStore, userId, cancellationToken);
        }
        catch
        {
            await storage.DeleteAsync(stored.Key, FileVisibility.Public, CancellationToken.None);
            throw;
        }

        return await LoadAsync(seller.Id, productId, cancellationToken);
    }

    public async Task<Result<ProductDetailResponse>> DeleteImageAsync(long userId, long productId, long imageId, CancellationToken cancellationToken = default)
    {
        var seller = await SellerAsync(userId, cancellationToken);
        if (seller is null) return NotApproved;

        var fileKey = await products.DeleteImageAsync(seller.Id, productId, imageId, userId, cancellationToken);
        if (!string.IsNullOrEmpty(fileKey))
        {
            try
            {
                await storage.DeleteAsync(fileKey, FileVisibility.Public, cancellationToken);
            }
            catch (Exception ex)
            {
                // The record is gone; an orphan file is harmless and can be cleaned up later.
                logger.LogWarning(ex, "Could not delete product photo file {FileKey}.", fileKey);
            }
        }
        return await LoadAsync(seller.Id, productId, cancellationToken);
    }

    public async Task<Result<ProductDetailResponse>> ReorderImagesAsync(long userId, long productId, ReorderImagesRequest request,
        CancellationToken cancellationToken = default)
    {
        var seller = await SellerAsync(userId, cancellationToken);
        if (seller is null) return NotApproved;
        if (request.ImageIds.Distinct().Count() != request.ImageIds.Length)
            return Error.Validation("Catalog.InvalidImageOrder", "Each photo can appear only once.");

        await products.ReorderImagesAsync(seller.Id, productId, request.ImageIds, userId, cancellationToken);
        return await LoadAsync(seller.Id, productId, cancellationToken);
    }

    // ---------------------------------------------------------------------------------------------

    private async Task<Result<ProductDetailResponse>> SaveAsync(long userId, long? productId, SaveProductRequest request,
        CancellationToken cancellationToken)
    {
        var seller = await SellerAsync(userId, cancellationToken);
        if (seller is null) return NotApproved;

        var validation = Validate(request);
        if (validation is not null) return validation;

        var slug = SellerFormats.Slugify(string.IsNullOrWhiteSpace(request.Slug) ? request.Name : request.Slug);
        if (slug.Length < 3) slug = (slug + "-product").Trim('-');
        if (slug.Length > 140) slug = slug[..140].TrimEnd('-');

        var variants = request.Variants.Select((v, i) => new VariantWrite(
            i, v.Id, v.Sku.Trim().ToUpperInvariant(), decimal.Round(v.Mrp, 2), decimal.Round(v.SellingPrice, 2), v.WeightGrams,
            v.LengthCm, v.BreadthCm, v.HeightCm, v.IsActive, v.OptionValueIds.Distinct().ToList())).ToList();

        var write = new ProductWrite(
            productId,
            RowVersion.Decode(request.RowVersion),
            request.CategoryId,
            request.BrandId is > 0 ? request.BrandId : null,
            request.Name.Trim(),
            slug,
            request.ShortDescription?.Trim(),
            request.Description?.Trim(),
            string.IsNullOrWhiteSpace(request.HsnCode) ? null : request.HsnCode.Trim(),
            request.GstRate,
            request.ReturnPolicyDays,
            request.IsCodAllowed,
            request.ImageNote?.Trim(),
            variants,
            request.Specs.Select(s => (s.Label.Trim(), s.Value.Trim())).ToList(),
            request.Highlights.Select(h => h.Trim()).Where(h => h.Length > 0).ToList(),
            request.AttributeValueIds.Distinct().ToList(),
            AutoApprove: seller.IsOfficialStore);

        long savedId;
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var saved = await products.SaveAsync(seller.Id, write, userId, cancellationToken);
            savedId = saved.Product.Id;

            // Stock lives in the inventory module: set it for new variants (0 unless given) and wherever a number was sent.
            var stock = saved.Variants
                .Select(k => (Key: k, Input: request.Variants[k.RowKey]))
                .Where(x => x.Input.Id is null || x.Input.Stock is not null)
                .Select(x => new StockLevelWrite(x.Key.VariantId, x.Input.Stock ?? 0, x.Input.LowStockThreshold))
                .ToList();
            if (stock.Count > 0)
                await inventory.SetStockAsync(seller.Id, stock, productId is null ? StockChangeReason.Initial : StockChangeReason.Adjustment,
                    "Product form", allowCreate: true, userId, cancellationToken);

            await unitOfWork.CommitAsync(cancellationToken);
            logger.LogInformation("Seller {SellerCode} saved product {ProductCode} ({Variants} variants); status {Status}.",
                seller.SellerCode, saved.Product.ProductCode, saved.Variants.Count, saved.Product.Status);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }

        return await LoadAsync(seller.Id, savedId, cancellationToken);
    }

    /// <summary>Checks that need the whole request; the procedure re-checks everything against the catalogue.</summary>
    private static Error? Validate(SaveProductRequest request)
    {
        if (request.Variants.Length == 0) return Error.Validation("Catalog.VariantRequired", "Add at least one variant with a price.");
        if (request.Variants.Any(v => v.SellingPrice > v.Mrp))
            return Error.Validation("Catalog.InvalidPrice", "The selling price cannot be higher than the MRP.");

        var skus = request.Variants.Select(v => v.Sku.Trim().ToUpperInvariant()).ToList();
        if (skus.Distinct().Count() != skus.Count) return Error.Validation("Catalog.DuplicateSku", "Each variant needs its own SKU.");

        var ids = request.Variants.Where(v => v.Id is not null).Select(v => v.Id).ToList();
        if (ids.Distinct().Count() != ids.Count) return Error.Validation("Catalog.DuplicateVariant", "The same variant was sent twice.");

        if (request.Highlights.Any(h => h?.Length > 200)) return Error.Validation("Catalog.InvalidHighlight", "Highlights can be at most 200 characters.");
        return null;
    }

    private async Task<SellerSummaryRecord?> SellerAsync(long userId, CancellationToken cancellationToken)
    {
        var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
        return seller?.Status == SellerStatus.Approved ? seller : null;
    }

    private async Task<Result<ProductDetailResponse>> LoadAsync(long sellerId, long productId, CancellationToken cancellationToken)
    {
        var data = await products.GetAsync(productId, null, sellerId, publicOnly: false, cancellationToken);
        if (data is null) return ProductNotFound;
        return CatalogMapper.ToDetail(data, ProductView.Seller, await categories.GetAsync(includeInactive: true, cancellationToken));
    }
}

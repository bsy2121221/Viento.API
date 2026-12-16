using Microsoft.Extensions.Logging;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.DataAccess.IRepositories.Identity;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Catalog;
using Viento.Models.Common;
using Viento.Services.People;

namespace Viento.Services.Catalog;

/// <summary>Admin product moderation (permission catalog.approve): approve, reject, disable, reinstate, feature.</summary>
public interface IProductModerationService
{
    Task<PagedResult<ProductListItemResponse>> ListAsync(AdminProductListQuery query, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<ProductStatus, int>> GetStatusCountsAsync(CancellationToken cancellationToken = default);
    Task<Result<ProductDetailResponse>> GetAsync(long productId, CancellationToken cancellationToken = default);

    /// <param name="action">Approve, Reject, Disable or Reinstate.</param>
    Task<Result<ProductDetailResponse>> ApplyAsync(long productId, ProductAction action, ProductStatusRequest request, long adminId,
        CancellationToken cancellationToken = default);

    Task<Result<ProductDetailResponse>> SetFeaturedAsync(long productId, bool isFeatured, long adminId, CancellationToken cancellationToken = default);
}

internal sealed class ProductModerationService(
    IProductRepository products,
    ISellerRepository sellers,
    IUserRepository users,
    IOutboxRepository outbox,
    ICategoryCache categories,
    IUnitOfWork unitOfWork,
    ILogger<ProductModerationService> logger) : IProductModerationService
{
    private static readonly Error NotFound = Error.NotFound("Catalog.ProductNotFound", "Product not found.");

    public async Task<PagedResult<ProductListItemResponse>> ListAsync(AdminProductListQuery query, CancellationToken cancellationToken = default)
    {
        // The review queue reads best oldest-first.
        if (query.Status == ProductStatus.Pending && string.IsNullOrWhiteSpace(query.SortBy))
        {
            query.SortBy = "submittedAt";
            query.SortDir = "asc";
        }
        var page = await products.ListAsync(query.SellerId, query.Status, query.CategoryId, query.Search, lowStock: false, query, cancellationToken);
        return new PagedResult<ProductListItemResponse>(page.Items.Select(CatalogMapper.ToListItem).ToList(), page.TotalCount, page.PageNumber,
            page.PageSize);
    }

    public async Task<IReadOnlyDictionary<ProductStatus, int>> GetStatusCountsAsync(CancellationToken cancellationToken = default) =>
        (await products.GetStatusCountsAsync(null, cancellationToken)).ToDictionary(c => c.Status, c => c.Count);

    public async Task<Result<ProductDetailResponse>> GetAsync(long productId, CancellationToken cancellationToken = default)
    {
        var data = await products.GetAsync(productId, null, null, publicOnly: false, cancellationToken);
        if (data is null) return NotFound;
        return CatalogMapper.ToDetail(data, ProductView.Admin, await categories.GetAsync(includeInactive: true, cancellationToken));
    }

    public async Task<Result<ProductDetailResponse>> ApplyAsync(long productId, ProductAction action, ProductStatusRequest request, long adminId,
        CancellationToken cancellationToken = default)
    {
        var current = await products.GetAsync(productId, null, null, publicOnly: false, cancellationToken);
        if (current is null) return NotFound;
        var from = current.Product.Status;

        // Approve and reinstate both end in Live; keep them apart so each is only possible from its own status.
        var target = action switch
        {
            ProductAction.Approve when from == ProductStatus.Pending => ProductStatus.Live,
            ProductAction.Reject when from == ProductStatus.Pending => ProductStatus.Rejected,
            ProductAction.Disable when from == ProductStatus.Live => ProductStatus.Disabled,
            ProductAction.Reinstate when from == ProductStatus.Disabled => ProductStatus.Live,
            _ => (ProductStatus?)null,
        };
        if (target is null)
            return Error.Conflict("Catalog.InvalidStatusChange", action switch
            {
                ProductAction.Approve or ProductAction.Reject => "Only products waiting for approval can be approved or rejected.",
                ProductAction.Disable => "Only live products can be disabled.",
                ProductAction.Reinstate => "Only disabled products can be reinstated.",
                _ => "This action is not available to admins.",
            });

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (target is ProductStatus.Rejected or ProductStatus.Disabled && reason is null)
            return Error.Validation("Catalog.ReasonRequired", "Give a reason; the seller will see it.");

        var seller = await sellers.GetByIdAsync(current.Product.SellerId, cancellationToken);
        var owner = seller is null ? null : await users.GetAuthByIdAsync(seller.OwnerUserId, cancellationToken);

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var change = await products.ChangeStatusAsync(productId, null, target.Value, reason, RowVersion.Decode(request.RowVersion), adminId,
                cancellationToken);
            if (owner is not null)
                await outbox.EnqueueProductStatusChangedAsync(new ProductStatusChangedEvent(change.Id, change.ProductCode, change.Name,
                    change.FromStatus, change.ToStatus, reason, owner.User.MobileE164 ?? string.Empty), cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            logger.LogInformation("Admin {AdminId} moved product {ProductCode} from {From} to {To}.", adminId, change.ProductCode, change.FromStatus,
                change.ToStatus);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }

        return await GetAsync(productId, cancellationToken);
    }

    public async Task<Result<ProductDetailResponse>> SetFeaturedAsync(long productId, bool isFeatured, long adminId, CancellationToken cancellationToken = default)
    {
        await products.SetFeaturedAsync(productId, isFeatured, adminId, cancellationToken);
        return await GetAsync(productId, cancellationToken);
    }
}

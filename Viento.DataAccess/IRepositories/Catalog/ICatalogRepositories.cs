using Viento.Models.Catalog;
using Viento.Models.Common;

namespace Viento.DataAccess.IRepositories.Catalog;

/// <summary>catalog schema: categories, brands and attributes (admin-managed masters).</summary>
public interface ICatalogMasterRepository
{
    Task<IReadOnlyList<CategoryRecord>> ListCategoriesAsync(bool includeInactive, CancellationToken cancellationToken = default);
    Task<int> SaveCategoryAsync(CategoryWrite values, long userId, CancellationToken cancellationToken = default);
    Task<CategoryAttributesData> GetCategoryAttributesAsync(int categoryId, CancellationToken cancellationToken = default);
    Task SetCategoryAttributesAsync(int categoryId, IReadOnlyList<int> attributeIds, IReadOnlyList<int> requiredIds, long userId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BrandRecord>> ListBrandsAsync(bool includeInactive, string? search, CancellationToken cancellationToken = default);
    Task<int> SaveBrandAsync(BrandWrite values, long userId, CancellationToken cancellationToken = default);

    Task<AttributeListData> ListAttributesAsync(bool includeInactive, CancellationToken cancellationToken = default);
    Task<int> SaveAttributeAsync(AttributeWrite values, long userId, CancellationToken cancellationToken = default);
    Task<int> SaveAttributeValueAsync(AttributeValueWrite values, long userId, CancellationToken cancellationToken = default);
}

/// <summary>
/// catalog schema: products, variants and images. Seller methods take the SellerId resolved from the signed-in user
/// (never from the request); the procedures return "not found" for another seller's product.
/// </summary>
public interface IProductRepository
{
    Task<ProductSaveData> SaveAsync(long sellerId, ProductWrite values, long userId, CancellationToken cancellationToken = default);

    /// <param name="sellerId">Restricts to the seller's product (seller panel); null for admin or storefront.</param>
    /// <param name="publicOnly">Storefront: only live products of approved sellers in active categories.</param>
    Task<ProductData?> GetAsync(long? productId, string? slug, long? sellerId, bool publicOnly, CancellationToken cancellationToken = default);

    Task<PagedResult<ProductListRecord>> ListAsync(long? sellerId, ProductStatus? status, int? categoryId, string? search, bool lowStock,
        PagedRequest paging, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductStatusCount>> GetStatusCountsAsync(long? sellerId, CancellationToken cancellationToken = default);

    Task<ProductStatus> SubmitAsync(long sellerId, long productId, bool autoApprove, long userId, CancellationToken cancellationToken = default);

    /// <param name="sellerId">Set for seller actions (pause, resume, withdraw); null for admin moderation.</param>
    Task<ProductStatusChangeRecord> ChangeStatusAsync(long productId, long? sellerId, ProductStatus toStatus, string? reason, byte[]? rowVersion,
        long byUserId, CancellationToken cancellationToken = default);

    Task DeleteAsync(long sellerId, long productId, long userId, CancellationToken cancellationToken = default);
    Task SetFeaturedAsync(long productId, bool isFeatured, long userId, CancellationToken cancellationToken = default);
    Task UpdatePricesAsync(long sellerId, IReadOnlyList<VariantPriceWrite> prices, long userId, CancellationToken cancellationToken = default);

    Task<ProductImageRecord> AddImageAsync(long sellerId, long productId, ProductImageWrite image, bool autoApprove, long userId,
        CancellationToken cancellationToken = default);

    /// <summary>Returns the storage key of the removed image (null for seeded images).</summary>
    Task<string?> DeleteImageAsync(long sellerId, long productId, long imageId, long userId, CancellationToken cancellationToken = default);

    Task ReorderImagesAsync(long sellerId, long productId, IReadOnlyList<long> imageIds, long userId, CancellationToken cancellationToken = default);

    Task<ProductSearchData> SearchAsync(ProductSearchCriteria criteria, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<VariantLookupRecord>> GetVariantsAsync(IReadOnlyList<long> variantIds, CancellationToken cancellationToken = default);

    /// <summary>Product cards in the given order; products a buyer cannot see now are skipped.</summary>
    Task<IReadOnlyList<ProductCardRecord>> GetCardsAsync(IReadOnlyList<long> productIds, CancellationToken cancellationToken = default);
}

/// <summary>inventory schema: stock levels and movements.</summary>
public interface IInventoryRepository
{
    /// <param name="allowCreate">True right after saving new variants for this seller; false for bulk updates.</param>
    Task SetStockAsync(long sellerId, IReadOnlyList<StockLevelWrite> items, StockChangeReason reason, string? note, bool allowCreate, long userId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<StockListRecord>> ListAsync(long? sellerId, string? search, string? filter, PagedRequest paging,
        CancellationToken cancellationToken = default);

    Task<StockSummaryRecord> GetSummaryAsync(long? sellerId, CancellationToken cancellationToken = default);

    /// <summary>Reserves every line or none (throws Inventory.InsufficientStock).</summary>
    Task ReserveAsync(Guid checkoutSessionId, IReadOnlyList<Commerce.VariantQty> items, DateTime expiresAt, CancellationToken cancellationToken = default);

    Task ReleaseAsync(Guid checkoutSessionId, CancellationToken cancellationToken = default);

    /// <summary>Returns the number of reservation lines still active (0 = already expired).</summary>
    Task<int> ExtendAsync(Guid checkoutSessionId, DateTime expiresAt, CancellationToken cancellationToken = default);

    /// <summary>Converts the reservation into a sale for the placed order (throws Inventory.InsufficientStock).</summary>
    Task CommitAsync(Guid checkoutSessionId, IReadOnlyList<Commerce.VariantQty> items, long orderId, long byUserId,
        CancellationToken cancellationToken = default);

    Task<int> ExpireStaleAsync(int batchSize, CancellationToken cancellationToken = default);

    /// <summary>Puts units back on hand. <paramref name="reason"/>: Cancellation or Return.</summary>
    Task RestockAsync(IReadOnlyList<Commerce.VariantQty> items, StockChangeReason reason, string refType, long refId, string? note, long? byUserId,
        CancellationToken cancellationToken = default);

    /// <summary>Takes exchange replacement units out of available stock (throws Inventory.InsufficientStock).</summary>
    Task DeductAsync(IReadOnlyList<Commerce.VariantQty> items, string refType, long refId, string? note, long? byUserId,
        CancellationToken cancellationToken = default);
}

/// <summary>Public (storefront) reads of the sellers schema.</summary>
public interface IPublicSellerRepository
{
    Task<(PublicSellerRecord Seller, IReadOnlyList<SellerCategoryRecord> Categories)?> GetBySlugAsync(string slug,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PublicSellerRecord>> ListAsync(int top, CancellationToken cancellationToken = default);

    /// <summary>Owner mobile and email of each seller, for new-order alerts.</summary>
    /// <summary>Legal name, tax ids, contacts and addresses for shipping labels and GST invoices.</summary>
    Task<Viento.Models.Fulfilment.SellerShippingProfile?> GetShippingProfileAsync(long sellerId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Viento.Models.Sellers.SellerContactRecord>> GetContactsAsync(IReadOnlyList<long> sellerIds,
        CancellationToken cancellationToken = default);
}

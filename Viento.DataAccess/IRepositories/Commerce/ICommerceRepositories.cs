using Viento.Models.Cart;
using Viento.Models.Common;
using Viento.Models.Ordering;
using Viento.Models.Payments;
using Viento.Models.Promotions;

namespace Viento.DataAccess.IRepositories.Commerce;

/// <summary>A variant and a quantity (inventory.StockQtyTvp).</summary>
public sealed record VariantQty(long VariantId, int Qty);

/// <summary>cart schema: carts, wishlist and recently viewed.</summary>
public interface ICartRepository
{
    Task<CartData> GetAsync(CartOwner owner, CancellationToken cancellationToken = default);
    Task<CartWriteResult> AddItemAsync(CartOwner owner, long variantId, int qty, int maxQtyPerLine, int maxLines, CancellationToken cancellationToken = default);
    Task UpdateItemAsync(CartOwner owner, long variantId, int? qty, bool? savedForLater, int maxQtyPerLine, int maxLines,
        CancellationToken cancellationToken = default);
    Task RemoveItemAsync(CartOwner owner, long variantId, CancellationToken cancellationToken = default);
    Task ClearAsync(CartOwner owner, bool includeSaved, CancellationToken cancellationToken = default);
    Task<CartWriteResult> SetCouponAsync(CartOwner owner, string? couponCode, CancellationToken cancellationToken = default);
    Task<int> MergeGuestAsync(long userId, Guid guestToken, int maxQtyPerLine, int maxLines, CancellationToken cancellationToken = default);
    Task RemoveOrderedAsync(long userId, IReadOnlyList<VariantQty> items, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductRefRecord>> GetWishlistAsync(long userId, CancellationToken cancellationToken = default);
    Task AddToWishlistAsync(long userId, long productId, int maxItems, CancellationToken cancellationToken = default);
    Task RemoveFromWishlistAsync(long userId, long productId, CancellationToken cancellationToken = default);

    Task AddRecentlyViewedAsync(long userId, long productId, int keep, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProductRefRecord>> GetRecentlyViewedAsync(long userId, int top, CancellationToken cancellationToken = default);
}

/// <summary>promotions schema: coupons and their usage.</summary>
public interface ICouponRepository
{
    /// <param name="ownerSellerId">Set when a seller saves their own coupon.</param>
    Task<int> SaveAsync(CouponWrite values, long? ownerSellerId, long userId, CancellationToken cancellationToken = default);

    Task<PagedResult<CouponRecord>> ListAsync(long? sellerId, string? search, string? state, PagedRequest paging, CancellationToken cancellationToken = default);

    /// <param name="userId">Set at checkout to also count this user's previous uses.</param>
    Task<CouponData?> GetAsync(int? id, string? code, long? ownerSellerId, long? userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CouponRecord>> ListPublicAsync(int top, CancellationToken cancellationToken = default);

    Task RecordUsageAsync(int couponId, long userId, long orderId, decimal discountAmount, bool enforceLimits, CancellationToken cancellationToken = default);
}

/// <summary>ordering schema: checkout sessions and orders.</summary>
public interface IOrderRepository
{
    /// <summary>Returns the ids of the user's open sessions that were cancelled (release their stock).</summary>
    Task<IReadOnlyList<Guid>> CreateSessionAsync(CheckoutSessionWrite values, CancellationToken cancellationToken = default);

    Task<CheckoutSessionRecord?> GetSessionAsync(Guid sessionId, long? userId, CancellationToken cancellationToken = default);
    Task StartPaymentAsync(Guid sessionId, long userId, DateTime expiresAt, CancellationToken cancellationToken = default);
    Task<int> ExpireStaleSessionsAsync(int batchSize, CancellationToken cancellationToken = default);

    Task<OrderPlaceData> PlaceAsync(OrderPlaceWrite values, long byUserId, CancellationToken cancellationToken = default);

    Task<PagedResult<OrderListRecord>> ListAsync(OrderListFilter filter, PagedRequest paging, CancellationToken cancellationToken = default);
    Task<PagedResult<SellerOrderListRecord>> ListForSellerAsync(long sellerId, OrderStatus? status, string? search, PagedRequest paging,
        CancellationToken cancellationToken = default);

    /// <param name="statuses">Comma-separated status numbers (seller panel tabs).</param>
    Task<PagedResult<SellerOrderListRecord>> ListForSellerAsync(long sellerId, OrderStatus? status, string? statuses, string? search,
        PagedRequest paging, CancellationToken cancellationToken = default);

    Task<OrderData?> GetAsync(string orderNumber, long? userId, long? sellerId, CancellationToken cancellationToken = default);
}

/// <summary>payments schema: payment intents, gateway transactions and webhooks.</summary>
public interface IPaymentRepository
{
    Task<PaymentIntentRecord> CreateIntentAsync(Guid intentId, Guid checkoutSessionId, long userId, string gateway, decimal amount,
        CancellationToken cancellationToken = default);

    /// <summary>Returns the gateway order id now stored (the existing one if it was already set).</summary>
    Task<string?> SetGatewayOrderAsync(long id, string gatewayOrderId, CancellationToken cancellationToken = default);

    Task<PaymentIntentData?> GetAsync(Guid? intentId, string? gateway, string? gatewayOrderId, long? orderId, long? userId,
        CancellationToken cancellationToken = default);

    Task RecordTransactionAsync(long intentId, GatewayPayment payment, CancellationToken cancellationToken = default);
    Task CompleteAsync(long id, PaymentIntentStatus status, long? orderId, string? lastError, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PaymentIntentRecord>> ListPendingAsync(int minAgeSeconds, int maxAgeHours, int top, CancellationToken cancellationToken = default);

    Task<WebhookRecordResult> RecordWebhookAsync(string gateway, string eventId, string eventType, string payload, CancellationToken cancellationToken = default);
    Task MarkWebhookProcessedAsync(long id, string result, CancellationToken cancellationToken = default);
}

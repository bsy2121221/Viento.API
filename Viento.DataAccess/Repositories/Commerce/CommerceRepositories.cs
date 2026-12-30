using Dapper;
using Viento.DataAccess.Execution;
using Viento.DataAccess.IRepositories.Commerce;
using Viento.Models.Cart;
using Viento.Models.Common;
using Viento.Models.Ordering;
using Viento.Models.Payments;
using Viento.Models.Promotions;

namespace Viento.DataAccess.Repositories.Commerce;

internal sealed class CartRepository(IStoredProcedureExecutor sp) : ICartRepository
{
    public Task<CartData> GetAsync(CartOwner owner, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[cart].[usp_Cart_Get]", new { owner.UserId, owner.GuestToken }, async grid => new CartData(
            await grid.ReadSingleOrDefaultAsync<CartRecord>(),
            (await grid.ReadAsync<CartItemRecord>()).AsList()), cancellationToken);

    public async Task<CartWriteResult> AddItemAsync(CartOwner owner, long variantId, int qty, int maxQtyPerLine, int maxLines,
        CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<CartWriteResult>("[cart].[usp_Cart_AddItem]", new
        {
            owner.UserId,
            owner.GuestToken,
            VariantId = variantId,
            Qty = qty,
            MaxQtyPerLine = maxQtyPerLine,
            MaxLines = maxLines,
        }, cancellationToken))!;

    public Task UpdateItemAsync(CartOwner owner, long variantId, int? qty, bool? savedForLater, int maxQtyPerLine, int maxLines,
        CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[cart].[usp_Cart_UpdateItem]", new
        {
            owner.UserId,
            owner.GuestToken,
            VariantId = variantId,
            Qty = qty,
            IsSavedForLater = savedForLater,
            MaxQtyPerLine = maxQtyPerLine,
            MaxLines = maxLines,
        }, cancellationToken);

    public Task RemoveItemAsync(CartOwner owner, long variantId, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[cart].[usp_Cart_RemoveItem]", new { owner.UserId, owner.GuestToken, VariantId = variantId }, cancellationToken);

    public Task ClearAsync(CartOwner owner, bool includeSaved, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[cart].[usp_Cart_Clear]", new { owner.UserId, owner.GuestToken, IncludeSaved = includeSaved }, cancellationToken);

    public async Task<CartWriteResult> SetCouponAsync(CartOwner owner, string? couponCode, CancellationToken cancellationToken = default) =>
        await sp.QuerySingleOrDefaultAsync<CartWriteResult>("[cart].[usp_Cart_SetCoupon]",
            new { owner.UserId, owner.GuestToken, CouponCode = couponCode }, cancellationToken) ?? new CartWriteResult();

    public async Task<int> MergeGuestAsync(long userId, Guid guestToken, int maxQtyPerLine, int maxLines, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<int>("[cart].[usp_Cart_MergeGuest]", new
        {
            UserId = userId,
            GuestToken = guestToken,
            MaxQtyPerLine = maxQtyPerLine,
            MaxLines = maxLines,
        }, cancellationToken);

    public Task RemoveOrderedAsync(long userId, IReadOnlyList<VariantQty> items, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[cart].[usp_Cart_RemoveOrdered]", new { UserId = userId, Items = Tvp.StockQty(items) }, cancellationToken);

    public Task<IReadOnlyList<ProductRefRecord>> GetWishlistAsync(long userId, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<ProductRefRecord>("[cart].[usp_Wishlist_List]", new { UserId = userId }, cancellationToken);

    public Task AddToWishlistAsync(long userId, long productId, int maxItems, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[cart].[usp_Wishlist_Add]", new { UserId = userId, ProductId = productId, MaxItems = maxItems }, cancellationToken);

    public Task RemoveFromWishlistAsync(long userId, long productId, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[cart].[usp_Wishlist_Remove]", new { UserId = userId, ProductId = productId }, cancellationToken);

    public Task AddRecentlyViewedAsync(long userId, long productId, int keep, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[cart].[usp_RecentlyViewed_Add]", new { UserId = userId, ProductId = productId, Keep = keep }, cancellationToken);

    public Task<IReadOnlyList<ProductRefRecord>> GetRecentlyViewedAsync(long userId, int top, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<ProductRefRecord>("[cart].[usp_RecentlyViewed_List]", new { UserId = userId, Top = top }, cancellationToken);
}

internal sealed class CouponRepository(IStoredProcedureExecutor sp) : ICouponRepository
{
    public async Task<int> SaveAsync(CouponWrite v, long? ownerSellerId, long userId, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<int>("[promotions].[usp_Coupon_Save]", new
        {
            v.Id,
            v.Code,
            v.Title,
            v.Description,
            Type = (byte)v.Type,
            v.Value,
            v.MaxDiscount,
            v.MinOrderValue,
            v.StartsAt,
            v.EndsAt,
            v.TotalLimit,
            v.PerUserLimit,
            FundedBy = (byte)v.FundedBy,
            v.SellerId,
            v.IsPublic,
            v.IsActive,
            CategoryIds = Tvp.IdList(v.CategoryIds),
            ProductIds = Tvp.IdList(v.ProductIds),
            SellerIds = Tvp.IdList(v.SellerIds),
            OwnerSellerId = ownerSellerId,
            RowVer = v.RowVer,
            UserId = userId,
        }, cancellationToken);

    public Task<PagedResult<CouponRecord>> ListAsync(long? sellerId, string? search, string? state, PagedRequest paging,
        CancellationToken cancellationToken = default) =>
        sp.QueryPagedAsync<CouponRecord>("[promotions].[usp_Coupon_List]", new
        {
            SellerId = sellerId,
            Search = search,
            State = state,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, paging, cancellationToken);

    public Task<CouponData?> GetAsync(int? id, string? code, long? ownerSellerId, long? userId, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[promotions].[usp_Coupon_Get]", new { Id = id, Code = code, OwnerSellerId = ownerSellerId, UserId = userId },
            async grid =>
            {
                var coupon = await grid.ReadSingleOrDefaultAsync<CouponRecord>();
                var categories = (await grid.ReadAsync<int>()).AsList();
                var products = (await grid.ReadAsync<long>()).AsList();
                var sellers = (await grid.ReadAsync<long>()).AsList();
                return coupon is null ? null : new CouponData(coupon, categories, products, sellers);
            }, cancellationToken);

    public Task<IReadOnlyList<CouponRecord>> ListPublicAsync(int top, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<CouponRecord>("[promotions].[usp_Coupon_ListPublic]", new { Top = top }, cancellationToken);

    public Task RecordUsageAsync(int couponId, long userId, long orderId, decimal discountAmount, bool enforceLimits,
        CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[promotions].[usp_CouponUsage_Record]", new
        {
            CouponId = couponId,
            UserId = userId,
            OrderId = orderId,
            DiscountAmount = discountAmount,
            EnforceLimits = enforceLimits,
        }, cancellationToken);
}

internal sealed class OrderRepository(IStoredProcedureExecutor sp) : IOrderRepository
{
    public Task<IReadOnlyList<Guid>> CreateSessionAsync(CheckoutSessionWrite v, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<Guid>("[ordering].[usp_CheckoutSession_Create]", new
        {
            v.SessionId,
            v.UserId,
            v.PersonAddressId,
            ShippingAddress = v.ShippingAddressJson,
            v.CouponId,
            v.CouponCode,
            PricingSnapshot = v.PricingSnapshotJson,
            v.Pricing.ItemCount,
            v.Pricing.ItemsTotal,
            v.Pricing.DiscountTotal,
            v.Pricing.ShippingTotal,
            v.Pricing.TaxTotal,
            v.Pricing.GrandTotal,
            v.Pricing.CodFee,
            v.Pricing.IsCodAvailable,
            v.Pricing.CodUnavailableReason,
            v.ExpiresAt,
        }, cancellationToken);

    public Task<CheckoutSessionRecord?> GetSessionAsync(Guid sessionId, long? userId, CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<CheckoutSessionRecord>("[ordering].[usp_CheckoutSession_Get]",
            new { SessionId = sessionId, UserId = userId }, cancellationToken);

    public Task StartPaymentAsync(Guid sessionId, long userId, DateTime expiresAt, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[ordering].[usp_CheckoutSession_StartPayment]",
            new { SessionId = sessionId, UserId = userId, ExpiresAt = expiresAt }, cancellationToken);

    public async Task<int> ExpireStaleSessionsAsync(int batchSize, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<int>("[ordering].[usp_CheckoutSession_ExpireStale]", new { BatchSize = batchSize }, cancellationToken);

    public Task<OrderPlaceData> PlaceAsync(OrderPlaceWrite v, long byUserId, CancellationToken cancellationToken = default)
    {
        var p = v.Pricing;
        var items = Tvp.Create("[ordering].[OrderItemTvp]", t =>
        {
            t.Columns.Add("RowKey", typeof(int));
            t.Columns.Add("SellerId", typeof(long));
            t.Columns.Add("VariantId", typeof(long));
            t.Columns.Add("ProductId", typeof(long));
            t.Columns.Add("ProductName", typeof(string));
            t.Columns.Add("ProductSlug", typeof(string));
            t.Columns.Add("VariantText", typeof(string));
            t.Columns.Add("Sku", typeof(string));
            t.Columns.Add("ImageUrl", typeof(string));
            t.Columns.Add("HsnCode", typeof(string));
            t.Columns.Add("GstRate", typeof(decimal));
            t.Columns.Add("Mrp", typeof(decimal));
            t.Columns.Add("UnitPrice", typeof(decimal));
            t.Columns.Add("Qty", typeof(int));
            t.Columns.Add("Discount", typeof(decimal));
            t.Columns.Add("TaxAmount", typeof(decimal));
            t.Columns.Add("LineTotal", typeof(decimal));
            t.Columns.Add("ReturnPolicyDays", typeof(byte));
        }, p.Lines.Select((l, i) => new object?[]
        {
            i + 1, l.SellerId, l.VariantId, l.ProductId, l.ProductName, l.ProductSlug, l.VariantText, l.Sku, l.ImageUrl, l.HsnCode, l.GstRate,
            l.Mrp, l.UnitPrice, l.Qty, l.Discount, l.TaxAmount, l.LineTotal, l.ReturnPolicyDays,
        }));

        var sellers = Tvp.Create("[ordering].[SellerOrderTvp]", t =>
        {
            t.Columns.Add("SellerId", typeof(long));
            t.Columns.Add("Sequence", typeof(int));
            t.Columns.Add("ItemCount", typeof(int));
            t.Columns.Add("ItemsTotal", typeof(decimal));
            t.Columns.Add("PlatformDiscount", typeof(decimal));
            t.Columns.Add("SellerDiscount", typeof(decimal));
            t.Columns.Add("ShippingFee", typeof(decimal));
            t.Columns.Add("TaxTotal", typeof(decimal));
        }, p.Sellers.Select(s => new object?[]
        {
            s.SellerId, s.Sequence, s.ItemCount, s.ItemsTotal, s.PlatformDiscount, s.SellerDiscount, s.ShippingFee, s.TaxTotal,
        }));

        var a = v.Address;
        return sp.QueryMultipleAsync("[ordering].[usp_Order_Place]", new
        {
            v.SessionId,
            v.UserId,
            PaymentMethod = (byte)v.PaymentMethod,
            PaymentStatus = (byte)v.PaymentStatus,
            p.ItemsTotal,
            p.DiscountTotal,
            p.ShippingTotal,
            p.TaxTotal,
            v.CodFee,
            CodFeePerSeller = v.PaymentMethod == PaymentMethod.Cod && p.CodSellerCount > 0 ? p.CodFeePerSeller : (decimal?)null,
            GrandTotal = p.GrandTotal + v.CodFee,
            v.CouponCode,
            v.BuyerName,
            BuyerMobile = v.BuyerMobileE164,
            v.BuyerEmail,
            ShipContactName = a.ContactName,
            ShipContactMobile = a.ContactMobile,
            ShipLine1 = a.Line1,
            ShipLine2 = a.Line2,
            ShipLandmark = a.Landmark,
            ShipCity = a.City,
            ShipStateName = a.StateName,
            ShipStateCode = a.StateCode,
            ShipPincode = a.Pincode,
            Items = items,
            SellerOrders = sellers,
            v.AllowClosedSession,
            ByUserId = byUserId,
        }, async grid => new OrderPlaceData(
            await grid.ReadSingleAsync<OrderPlaceResult>(),
            (await grid.ReadAsync<PlacedSellerOrder>()).AsList()), cancellationToken);
    }

    public Task<PagedResult<OrderListRecord>> ListAsync(OrderListFilter f, PagedRequest paging, CancellationToken cancellationToken = default) =>
        sp.QueryPagedAsync<OrderListRecord>("[ordering].[usp_Order_List]", new
        {
            f.UserId,
            Status = (byte?)f.Status,
            PaymentStatus = (byte?)f.PaymentStatus,
            PaymentMethod = (byte?)f.PaymentMethod,
            f.Search,
            f.FromDate,
            f.ToDate,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, paging, cancellationToken);

    public Task<PagedResult<SellerOrderListRecord>> ListForSellerAsync(long sellerId, OrderStatus? status, string? search, PagedRequest paging,
        CancellationToken cancellationToken = default) => ListForSellerAsync(sellerId, status, null, search, paging, cancellationToken);

    public Task<PagedResult<SellerOrderListRecord>> ListForSellerAsync(long sellerId, OrderStatus? status, string? statuses, string? search,
        PagedRequest paging, CancellationToken cancellationToken = default) =>
        sp.QueryPagedAsync<SellerOrderListRecord>("[ordering].[usp_SellerOrder_List]", new
        {
            SellerId = sellerId,
            Status = (byte?)status,
            Statuses = statuses,
            Search = search,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, paging, cancellationToken);

    public Task<OrderData?> GetAsync(string orderNumber, long? userId, long? sellerId, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[ordering].[usp_Order_Get]", new { OrderNumber = orderNumber, UserId = userId, SellerId = sellerId }, async grid =>
        {
            var order = await grid.ReadSingleOrDefaultAsync<OrderRecord>();
            var addresses = (await grid.ReadAsync<OrderAddressRecord>()).AsList();
            var sellerOrders = (await grid.ReadAsync<SellerOrderRecord>()).AsList();
            var items = (await grid.ReadAsync<OrderItemRecord>()).AsList();
            var history = (await grid.ReadAsync<OrderHistoryRecord>()).AsList();
            var invoices = (await grid.ReadAsync<Viento.Models.Fulfilment.DocumentRefRecord>()).AsList();
            var creditNotes = (await grid.ReadAsync<Viento.Models.Fulfilment.DocumentRefRecord>()).AsList();
            var returns = (await grid.ReadAsync<Viento.Models.Fulfilment.OrderReturnRecord>()).AsList();
            var cancellations = (await grid.ReadAsync<Viento.Models.Fulfilment.OrderCancellationRecord>()).AsList();
            return order is null ? null : new OrderData(order, addresses, sellerOrders, items, history, invoices, creditNotes, returns, cancellations);
        }, cancellationToken);
}

internal sealed class PaymentRepository(IStoredProcedureExecutor sp) : IPaymentRepository
{
    public async Task<PaymentIntentRecord> CreateIntentAsync(Guid intentId, Guid checkoutSessionId, long userId, string gateway, decimal amount,
        CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<PaymentIntentRecord>("[payments].[usp_PaymentIntent_Create]", new
        {
            IntentId = intentId,
            CheckoutSessionId = checkoutSessionId,
            UserId = userId,
            Gateway = gateway,
            Amount = amount,
        }, cancellationToken))
        ?? throw new BusinessException(Error.Conflict("Payments.IntentConflict", "This payment belongs to another account."));

    public Task<string?> SetGatewayOrderAsync(long id, string gatewayOrderId, CancellationToken cancellationToken = default) =>
        sp.ExecuteScalarAsync<string?>("[payments].[usp_PaymentIntent_SetGatewayOrder]", new { Id = id, GatewayOrderId = gatewayOrderId },
            cancellationToken);

    public Task<PaymentIntentData?> GetAsync(Guid? intentId, string? gateway, string? gatewayOrderId, long? orderId, long? userId,
        CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[payments].[usp_PaymentIntent_Get]", new
        {
            IntentId = intentId,
            Gateway = gateway,
            GatewayOrderId = gatewayOrderId,
            OrderId = orderId,
            UserId = userId,
        }, async grid =>
        {
            var intent = await grid.ReadSingleOrDefaultAsync<PaymentIntentRecord>();
            var transactions = (await grid.ReadAsync<PaymentTransactionRecord>()).AsList();
            return intent is null ? null : new PaymentIntentData(intent, transactions);
        }, cancellationToken);

    public Task RecordTransactionAsync(long intentId, GatewayPayment p, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[payments].[usp_PaymentTransaction_Record]", new
        {
            IntentId = intentId,
            GatewayPaymentId = p.PaymentId,
            Method = p.Method,
            Amount = p.AmountPaise / 100m,
            Status = (byte)p.Status,
            ErrorCode = p.ErrorCode,
            ErrorDescription = p.ErrorDescription,
            RawResponse = p.RawJson,
        }, cancellationToken);

    public Task CompleteAsync(long id, PaymentIntentStatus status, long? orderId, string? lastError, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[payments].[usp_PaymentIntent_Complete]",
            new { Id = id, Status = (byte)status, OrderId = orderId, LastError = lastError }, cancellationToken);

    public Task<IReadOnlyList<PaymentIntentRecord>> ListPendingAsync(int minAgeSeconds, int maxAgeHours, int top,
        CancellationToken cancellationToken = default) =>
        sp.QueryAsync<PaymentIntentRecord>("[payments].[usp_PaymentIntent_ListPending]",
            new { MinAgeSeconds = minAgeSeconds, MaxAgeHours = maxAgeHours, Top = top }, cancellationToken);

    public async Task<WebhookRecordResult> RecordWebhookAsync(string gateway, string eventId, string eventType, string payload,
        CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<WebhookRecordResult>("[payments].[usp_Webhook_Record]", new
        {
            Gateway = gateway,
            EventId = eventId,
            EventType = eventType,
            Payload = payload,
        }, cancellationToken))!;

    public Task MarkWebhookProcessedAsync(long id, string result, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[payments].[usp_Webhook_MarkProcessed]", new { Id = id, Result = result }, cancellationToken);
}

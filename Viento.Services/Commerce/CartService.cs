using Microsoft.Extensions.Options;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.DataAccess.IRepositories.Commerce;
using Viento.Models.Cart;
using Viento.Models.Catalog;
using Viento.Models.Common;
using Viento.Models.Ordering;
using Viento.Services.Catalog;
using Viento.Services.Finance;

namespace Viento.Services.Commerce;

/// <summary>
/// Server cart for signed-in customers and guests (guest carts are found by the X-Cart-Token header), merged on sign-in.
/// The cart stores only variant ids and quantities; it is always priced from the live catalogue with the same engine as
/// checkout. Lines that can no longer be bought are moved to "Saved for later", and quantities above the stock are
/// reduced, with a notice for the shopper.
/// </summary>
public interface ICartService
{
    Task<CartResponse> GetAsync(CartOwner owner, CancellationToken cancellationToken = default);
    Task<Result<CartResponse>> AddAsync(CartOwner owner, AddCartItemRequest request, CancellationToken cancellationToken = default);
    Task<Result<CartResponse>> UpdateAsync(CartOwner owner, long variantId, UpdateCartItemRequest request, CancellationToken cancellationToken = default);
    Task<CartResponse> RemoveAsync(CartOwner owner, long variantId, CancellationToken cancellationToken = default);
    Task<CartResponse> ClearAsync(CartOwner owner, CancellationToken cancellationToken = default);
    Task<Result<CartResponse>> ApplyCouponAsync(CartOwner owner, ApplyCouponRequest request, CancellationToken cancellationToken = default);
    Task<CartResponse> RemoveCouponAsync(CartOwner owner, CancellationToken cancellationToken = default);

    /// <summary>Moves a guest cart into the signed-in customer's cart.</summary>
    Task<CartResponse> MergeAsync(long userId, Guid? guestToken, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ProductCardResponse>> GetWishlistAsync(long userId, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<long>>> AddToWishlistAsync(long userId, long productId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<long>> RemoveFromWishlistAsync(long userId, long productId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<long>> GetWishlistIdsAsync(long userId, CancellationToken cancellationToken = default);

    Task<Result> AddRecentlyViewedAsync(long userId, long productId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProductCardResponse>> GetRecentlyViewedAsync(long userId, int top, CancellationToken cancellationToken = default);
}

/// <summary>The cart as checkout needs it: active lines with their live variant details, already checked.</summary>
internal sealed record CartSnapshot(CartData Data, IReadOnlyList<PricingLine> Lines, IReadOnlyList<string> Notices);

internal interface ICartReader
{
    /// <summary>Loads the cart, fixes lines that changed (moving or trimming them) and returns what is left.</summary>
    Task<CartSnapshot> LoadAsync(CartOwner owner, CancellationToken cancellationToken = default);
}

internal sealed class CartService(
    ICartRepository carts,
    IProductRepository products,
    ICouponLoader couponLoader,
    IOptions<CheckoutOptions> options,
    IMarketplaceSettingsService marketplace,
    IClock clock) : ICartService, ICartReader
{
    private readonly CheckoutOptions _options = options.Value;

    private static readonly Error VariantNotFound = Error.NotFound("Cart.VariantNotFound", "This product is not available.");

    public async Task<CartResponse> GetAsync(CartOwner owner, CancellationToken cancellationToken = default) =>
        await BuildAsync(owner, await LoadAsync(owner, cancellationToken), cancellationToken);

    public async Task<Result<CartResponse>> AddAsync(CartOwner owner, AddCartItemRequest request, CancellationToken cancellationToken = default)
    {
        var variant = (await products.GetVariantsAsync([request.VariantId], cancellationToken)).FirstOrDefault();
        if (variant is null || !variant.IsPurchasable) return VariantNotFound;
        if (variant.Available <= 0)
            return Error.Conflict("Cart.OutOfStock", $"{variant.ProductName} is currently out of stock.");

        var data = await carts.GetAsync(owner, cancellationToken);
        var existing = data.Items.FirstOrDefault(i => i.VariantId == request.VariantId && !i.IsSavedForLater)?.Qty ?? 0;
        var wanted = existing + request.Quantity;
        if (wanted > variant.Available)
        {
            var left = variant.Available - existing;
            return Error.Conflict("Cart.NotEnoughStock", left > 0
                ? $"You can add only {left} more. {variant.Available} in stock."
                : $"You already have all {variant.Available} available units in your cart.");
        }

        var written = await carts.AddItemAsync(owner, request.VariantId, request.Quantity, _options.MaxQtyPerLine, _options.MaxCartLines, cancellationToken);
        var newOwner = owner.IsUser ? owner : owner with { GuestToken = written.GuestToken ?? owner.GuestToken };
        return await GetAsync(newOwner, cancellationToken);
    }

    public async Task<Result<CartResponse>> UpdateAsync(CartOwner owner, long variantId, UpdateCartItemRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Quantity is null && request.SavedForLater is null)
            return Error.Validation("Cart.NothingToChange", "Send a new quantity or savedForLater.");

        var movingToCart = request.SavedForLater == false;
        if (request.Quantity is not null || movingToCart)
        {
            var variant = (await products.GetVariantsAsync([variantId], cancellationToken)).FirstOrDefault();
            if (variant is null || !variant.IsPurchasable || variant.Available <= 0)
            {
                if (request.SavedForLater != true)
                    return Error.Conflict("Cart.OutOfStock", $"{variant?.ProductName ?? "This item"} is currently out of stock.");
            }
            else if (request.Quantity is { } q && q > variant.Available)
                return Error.Conflict("Cart.NotEnoughStock", $"Only {variant.Available} units of {variant.ProductName} are in stock.");
            else if (request.Quantity is null && movingToCart)
            {
                // Moving back to the cart: keep the saved quantity within stock.
                var data = await carts.GetAsync(owner, cancellationToken);
                var saved = data.Items.FirstOrDefault(i => i.VariantId == variantId);
                if (saved is not null && saved.Qty > variant.Available)
                    await carts.UpdateItemAsync(owner, variantId, variant.Available, null, _options.MaxQtyPerLine, _options.MaxCartLines, cancellationToken);
            }
        }

        await carts.UpdateItemAsync(owner, variantId, request.Quantity, request.SavedForLater, _options.MaxQtyPerLine, _options.MaxCartLines,
            cancellationToken);
        return await GetAsync(owner, cancellationToken);
    }

    public async Task<CartResponse> RemoveAsync(CartOwner owner, long variantId, CancellationToken cancellationToken = default)
    {
        await carts.RemoveItemAsync(owner, variantId, cancellationToken);
        return await GetAsync(owner, cancellationToken);
    }

    public async Task<CartResponse> ClearAsync(CartOwner owner, CancellationToken cancellationToken = default)
    {
        await carts.ClearAsync(owner, includeSaved: false, cancellationToken);
        return await GetAsync(owner, cancellationToken);
    }

    public async Task<Result<CartResponse>> ApplyCouponAsync(CartOwner owner, ApplyCouponRequest request, CancellationToken cancellationToken = default)
    {
        var code = CouponService.NormaliseCode(request.Code);
        var snapshot = await LoadAsync(owner, cancellationToken);
        if (snapshot.Lines.Count == 0)
            return Error.Validation("Cart.Empty", "Add an item to your cart before applying a coupon.");

        var coupon = await couponLoader.LoadAsync(code, owner.UserId, cancellationToken);
        var pricing = PricingEngine.Price(snapshot.Lines, coupon, code, null, _options, await marketplace.GetAsync(cancellationToken), clock.UtcNow);
        if (pricing.Coupon is not { IsApplied: true })
            return Error.Validation("Cart.CouponNotApplicable", pricing.Coupon?.Message ?? "This coupon code is not valid.");

        await carts.SetCouponAsync(owner, coupon!.Data.Coupon.Code, cancellationToken);
        return await GetAsync(owner, cancellationToken);
    }

    public async Task<CartResponse> RemoveCouponAsync(CartOwner owner, CancellationToken cancellationToken = default)
    {
        var data = await carts.GetAsync(owner, cancellationToken);
        if (data.Cart is not null) await carts.SetCouponAsync(owner, null, cancellationToken);
        return await GetAsync(owner, cancellationToken);
    }

    public async Task<CartResponse> MergeAsync(long userId, Guid? guestToken, CancellationToken cancellationToken = default)
    {
        if (guestToken is { } token && token != Guid.Empty)
            await carts.MergeGuestAsync(userId, token, _options.MaxQtyPerLine, _options.MaxCartLines, cancellationToken);
        return await GetAsync(new CartOwner(userId, null), cancellationToken);
    }

    // ---------------------------------------------------------------- Wishlist and recently viewed

    public async Task<IReadOnlyList<ProductCardResponse>> GetWishlistAsync(long userId, CancellationToken cancellationToken = default)
    {
        var refs = await carts.GetWishlistAsync(userId, cancellationToken);
        if (refs.Count == 0) return [];
        return (await products.GetCardsAsync(refs.Select(r => r.ProductId).ToList(), cancellationToken)).Select(CatalogMapper.ToCard).ToList();
    }

    public async Task<IReadOnlyList<long>> GetWishlistIdsAsync(long userId, CancellationToken cancellationToken = default) =>
        (await carts.GetWishlistAsync(userId, cancellationToken)).Select(r => r.ProductId).ToList();

    public async Task<Result<IReadOnlyList<long>>> AddToWishlistAsync(long userId, long productId, CancellationToken cancellationToken = default)
    {
        if ((await products.GetCardsAsync([productId], cancellationToken)).Count == 0)
            return Error.NotFound("Catalog.ProductNotFound", "This product is not available.");
        await carts.AddToWishlistAsync(userId, productId, _options.MaxWishlistItems, cancellationToken);
        return Result.Success(await GetWishlistIdsAsync(userId, cancellationToken));
    }

    public async Task<IReadOnlyList<long>> RemoveFromWishlistAsync(long userId, long productId, CancellationToken cancellationToken = default)
    {
        await carts.RemoveFromWishlistAsync(userId, productId, cancellationToken);
        return await GetWishlistIdsAsync(userId, cancellationToken);
    }

    public async Task<Result> AddRecentlyViewedAsync(long userId, long productId, CancellationToken cancellationToken = default)
    {
        if ((await products.GetCardsAsync([productId], cancellationToken)).Count == 0)
            return Error.NotFound("Catalog.ProductNotFound", "This product is not available.");
        await carts.AddRecentlyViewedAsync(userId, productId, 30, cancellationToken);
        return Result.Success();
    }

    public async Task<IReadOnlyList<ProductCardResponse>> GetRecentlyViewedAsync(long userId, int top, CancellationToken cancellationToken = default)
    {
        var refs = await carts.GetRecentlyViewedAsync(userId, Math.Clamp(top, 1, 30), cancellationToken);
        if (refs.Count == 0) return [];
        return (await products.GetCardsAsync(refs.Select(r => r.ProductId).ToList(), cancellationToken)).Select(CatalogMapper.ToCard).ToList();
    }

    // ---------------------------------------------------------------- Loading and pricing

    public async Task<CartSnapshot> LoadAsync(CartOwner owner, CancellationToken cancellationToken = default)
    {
        if (!owner.IsUser && owner.GuestToken is null) return new CartSnapshot(new CartData(null, []), [], []);

        var data = await carts.GetAsync(owner, cancellationToken);
        if (data.Cart is null || data.Items.Count == 0) return new CartSnapshot(data, [], []);

        var variants = (await products.GetVariantsAsync(data.Items.Select(i => i.VariantId).ToList(), cancellationToken))
            .ToDictionary(v => v.VariantId);

        var notices = new List<string>();
        var lines = new List<PricingLine>();
        var changed = false;
        foreach (var item in data.Items.Where(i => !i.IsSavedForLater))
        {
            variants.TryGetValue(item.VariantId, out var v);
            if (v is null || !v.IsPurchasable || v.Available <= 0)
            {
                notices.Add($"{v?.ProductName ?? "An item"} is no longer available and was moved to Saved for later.");
                await carts.UpdateItemAsync(owner, item.VariantId, null, true, _options.MaxQtyPerLine, int.MaxValue, cancellationToken);
                changed = true;
                continue;
            }

            var qty = Math.Min(item.Qty, Math.Min(v.Available, _options.MaxQtyPerLine));
            if (qty != item.Qty)
            {
                notices.Add(qty < item.Qty && v.Available < item.Qty
                    ? $"{v.ProductName}: quantity reduced to {qty} (only {v.Available} in stock)."
                    : $"{v.ProductName}: quantity reduced to {qty} (limit per order).");
                await carts.UpdateItemAsync(owner, item.VariantId, qty, null, _options.MaxQtyPerLine, _options.MaxCartLines, cancellationToken);
                changed = true;
            }

            lines.Add(new PricingLine(v, qty));
        }

        if (changed) data = await carts.GetAsync(owner, cancellationToken);
        return new CartSnapshot(data, lines, notices);
    }

    private async Task<CartResponse> BuildAsync(CartOwner owner, CartSnapshot snapshot, CancellationToken cancellationToken)
    {
        var data = snapshot.Data;
        var token = owner.IsUser ? null : (data.Cart?.GuestToken ?? owner.GuestToken)?.ToString();
        if (data.Cart is null)
            return new CartResponse { CartToken = owner.IsUser ? null : token, MaxQuantityPerItem = _options.MaxQtyPerLine, Notices = snapshot.Notices };

        var code = data.Cart.CouponCode;
        var coupon = code is null ? null : await couponLoader.LoadAsync(code, owner.UserId, cancellationToken);
        var pricing = PricingEngine.Price(snapshot.Lines, coupon, code, null, _options, await marketplace.GetAsync(cancellationToken), clock.UtcNow);

        // Saved-for-later lines are shown with their current details but not priced.
        var savedItems = data.Items.Where(i => i.IsSavedForLater).ToList();
        var savedDetails = savedItems.Count == 0
            ? new Dictionary<long, VariantLookupRecord>()
            : (await products.GetVariantsAsync(savedItems.Select(i => i.VariantId).ToList(), cancellationToken)).ToDictionary(v => v.VariantId);

        var availability = snapshot.Lines.ToDictionary(l => l.Variant.VariantId, l => l.Variant);
        var items = pricing.Lines.Select(l => ToLine(l, availability[l.VariantId])).ToList();
        var saved = savedItems
            .Where(i => savedDetails.ContainsKey(i.VariantId))
            .Select(i => ToSavedLine(savedDetails[i.VariantId], i.Qty))
            .ToList();

        return new CartResponse
        {
            CartToken = token,
            Items = items,
            SavedForLater = saved,
            Count = items.Sum(i => i.Quantity),
            Totals = new CartTotalsResponse
            {
                MrpTotal = pricing.MrpTotal,
                ItemsTotal = pricing.ItemsTotal,
                Discount = pricing.DiscountTotal,
                Shipping = pricing.ShippingTotal,
                ShippingDiscount = pricing.ShippingDiscount,
                Tax = pricing.TaxTotal,
                Total = pricing.GrandTotal,
                Savings = pricing.MrpTotal - pricing.ItemsTotal + pricing.DiscountTotal + pricing.ShippingDiscount,
                AddForFreeShipping = pricing.Sellers.Count == 1 ? pricing.Sellers[0].AddForFreeShipping : null,
                SellerCount = pricing.Sellers.Count,
                IsFreeDelivery = pricing.IsFreeDelivery,
                CodFeePerSeller = pricing.CodFeePerSeller,
            },
            Coupon = pricing.Coupon is null ? null : new AppliedCouponResponse
            {
                Code = pricing.Coupon.Code,
                Title = pricing.Coupon.Title,
                Type = pricing.Coupon.Type,
                IsApplied = pricing.Coupon.IsApplied,
                Discount = pricing.Coupon.Discount,
                Message = pricing.Coupon.Message,
            },
            Notices = snapshot.Notices,
            MaxQuantityPerItem = _options.MaxQtyPerLine,
        };
    }

    private static CartLineResponse ToLine(PricedLine l, VariantLookupRecord v) => new()
    {
        VariantId = l.VariantId,
        ProductId = l.ProductId,
        ProductName = l.ProductName,
        ProductSlug = l.ProductSlug,
        VariantText = l.VariantText,
        Sku = l.Sku,
        ImageUrl = l.ImageUrl,
        Seller = new SellerRefResponse { Id = l.SellerId, Name = l.SellerName, Slug = l.SellerSlug },
        Mrp = l.Mrp,
        UnitPrice = l.UnitPrice,
        Quantity = l.Qty,
        LineTotal = l.GrossTotal,
        Discount = l.Discount,
        Available = Math.Max(0, v.Available),
        IsAvailable = true,
        IsCodAllowed = l.IsCodAllowed,
        ReturnPolicyDays = l.ReturnPolicyDays,
    };

    private static CartLineResponse ToSavedLine(VariantLookupRecord v, int qty) => new()
    {
        VariantId = v.VariantId,
        ProductId = v.ProductId,
        ProductName = v.ProductName,
        ProductSlug = v.ProductSlug,
        VariantText = v.VariantText,
        Sku = v.Sku,
        ImageUrl = v.ImageUrl,
        Seller = new SellerRefResponse { Id = v.SellerId, Name = v.SellerName, Slug = v.SellerSlug },
        Mrp = v.Mrp,
        UnitPrice = v.SellingPrice,
        Quantity = qty,
        LineTotal = PricingEngine.Round(v.SellingPrice * qty),
        Available = v.IsPurchasable ? Math.Max(0, v.Available) : 0,
        IsAvailable = v.IsPurchasable && v.Available > 0,
        IsCodAllowed = v.IsCodAllowed,
        ReturnPolicyDays = v.ReturnPolicyDays,
    };
}

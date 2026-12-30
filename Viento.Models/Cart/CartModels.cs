using System.ComponentModel.DataAnnotations;
using Viento.Models.Catalog;
using Viento.Models.Promotions;

namespace Viento.Models.Cart;

// ---------------------------------------------------------------- Records (stored procedure results)

/// <summary>cart.usp_Cart_Get result 1.</summary>
public sealed class CartRecord
{
    public long Id { get; init; }
    public long? UserId { get; init; }
    public Guid? GuestToken { get; init; }
    public string? CouponCode { get; init; }
    public DateTime UpdatedAt { get; init; }
}

/// <summary>cart.usp_Cart_Get result 2.</summary>
public sealed class CartItemRecord
{
    public long VariantId { get; init; }
    public int Qty { get; init; }
    public bool IsSavedForLater { get; init; }
    public DateTime AddedAt { get; init; }
}

public sealed record CartData(CartRecord? Cart, IReadOnlyList<CartItemRecord> Items);

/// <summary>cart.usp_Cart_AddItem / usp_Cart_SetCoupon result.</summary>
public sealed class CartWriteResult
{
    public Guid? GuestToken { get; init; }
    public int Qty { get; init; }
}

/// <summary>cart.usp_Wishlist_List / usp_RecentlyViewed_List row.</summary>
public sealed class ProductRefRecord
{
    public long ProductId { get; init; }
    public DateTime AddedAt { get; init; }
    public DateTime ViewedAt { get; init; }
}

/// <summary>Who owns a cart in this request: a signed-in customer, or a guest with the token from X-Cart-Token.</summary>
public readonly record struct CartOwner(long? UserId, Guid? GuestToken)
{
    public bool IsUser => UserId is not null;
}

// ---------------------------------------------------------------- Requests

public sealed class AddCartItemRequest
{
    [Range(1, long.MaxValue)]
    public long VariantId { get; init; }

    [Range(1, 100)]
    public int Quantity { get; init; } = 1;
}

public sealed class UpdateCartItemRequest
{
    /// <summary>New quantity. Leave out to keep it.</summary>
    [Range(1, 100)]
    public int? Quantity { get; init; }

    /// <summary>true = move to "Saved for later", false = move back to the cart. Leave out to keep it.</summary>
    public bool? SavedForLater { get; init; }
}

public sealed class ApplyCouponRequest
{
    [Required, StringLength(30, MinimumLength = 3)]
    public string Code { get; init; } = string.Empty;
}

// ---------------------------------------------------------------- Responses

/// <summary>The cart, priced with the same engine as checkout (shipping is an estimate until an address is chosen).</summary>
public sealed class CartResponse
{
    /// <summary>Guest carts only: keep this and send it back in the X-Cart-Token header.</summary>
    public string? CartToken { get; init; }

    public IReadOnlyList<CartLineResponse> Items { get; init; } = [];
    public IReadOnlyList<CartLineResponse> SavedForLater { get; init; } = [];

    /// <summary>Number of units in the cart (not saved for later).</summary>
    public int Count { get; init; }

    public CartTotalsResponse Totals { get; init; } = new();
    public AppliedCouponResponse? Coupon { get; init; }

    /// <summary>Changes made automatically because stock or availability changed (shown once).</summary>
    public IReadOnlyList<string> Notices { get; init; } = [];

    /// <summary>Most items allowed per line.</summary>
    public int MaxQuantityPerItem { get; init; }
}

public sealed class CartLineResponse
{
    public long VariantId { get; init; }
    public long ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string ProductSlug { get; init; } = string.Empty;
    public string? VariantText { get; init; }
    public string Sku { get; init; } = string.Empty;
    public string? ImageUrl { get; init; }
    public SellerRefResponse Seller { get; init; } = new();
    public decimal Mrp { get; init; }
    public decimal UnitPrice { get; init; }
    public int Quantity { get; init; }

    /// <summary>UnitPrice x Quantity before coupon discount.</summary>
    public decimal LineTotal { get; init; }

    /// <summary>Coupon discount on this line.</summary>
    public decimal Discount { get; init; }

    /// <summary>Units that can be bought right now (0 when unavailable).</summary>
    public int Available { get; init; }

    public bool IsAvailable { get; init; }
    public bool IsCodAllowed { get; init; }
    public int ReturnPolicyDays { get; init; }
}

public sealed class CartTotalsResponse
{
    /// <summary>Sum of MRP x quantity.</summary>
    public decimal MrpTotal { get; init; }

    /// <summary>Sum of selling price x quantity.</summary>
    public decimal ItemsTotal { get; init; }

    /// <summary>Coupon discount on the items.</summary>
    public decimal Discount { get; init; }

    public decimal Shipping { get; init; }

    /// <summary>Shipping waived by a free-delivery coupon.</summary>
    public decimal ShippingDiscount { get; init; }

    /// <summary>Buyers pay no delivery charge (shown as "Free Delivery").</summary>
    public bool IsFreeDelivery { get; init; }

    /// <summary>COD fee per seller parcel, charged at checkout only for cash on delivery.</summary>
    public decimal CodFeePerSeller { get; init; }

    /// <summary>GST contained in the item amounts.</summary>
    public decimal Tax { get; init; }

    /// <summary>ItemsTotal - Discount + Shipping (excludes any COD fee).</summary>
    public decimal Total { get; init; }

    /// <summary>MRP savings plus coupon savings.</summary>
    public decimal Savings { get; init; }

    /// <summary>Amount still needed (per seller) for free delivery, when it applies to a single seller cart.</summary>
    public decimal? AddForFreeShipping { get; init; }

    public int SellerCount { get; init; }
}

public sealed class AppliedCouponResponse
{
    public string Code { get; init; } = string.Empty;
    public string? Title { get; init; }
    public CouponType? Type { get; init; }
    public bool IsApplied { get; init; }

    /// <summary>Item discount plus waived shipping.</summary>
    public decimal Discount { get; init; }

    /// <summary>Why the coupon does not apply, or a hint ("Add ₹250 more").</summary>
    public string? Message { get; init; }
}

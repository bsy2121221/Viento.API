using Viento.Models.Promotions;

namespace Viento.Models.Ordering;

/// <summary>
/// Output of the pricing engine for a cart or checkout. Stored as JSON in ordering.CheckoutSessions.PricingSnapshot,
/// and the order is placed from it, so what the buyer saw is exactly what is charged.
/// All prices include GST. Amounts are rounded to the paisa.
/// </summary>
public sealed class PricingResult
{
    public List<PricedLine> Lines { get; init; } = [];
    public List<PricedSellerGroup> Sellers { get; init; } = [];

    public decimal MrpTotal { get; init; }
    public decimal ItemsTotal { get; init; }

    /// <summary>Coupon discount on items.</summary>
    public decimal DiscountTotal { get; init; }

    /// <summary>Shipping charged (after any free-delivery coupon).</summary>
    public decimal ShippingTotal { get; init; }

    /// <summary>Shipping waived by a free-delivery coupon.</summary>
    public decimal ShippingDiscount { get; init; }

    public decimal TaxTotal { get; init; }

    /// <summary>ItemsTotal - DiscountTotal + ShippingTotal. The COD fee is added only for cash on delivery.</summary>
    public decimal GrandTotal { get; init; }

    public CouponEvaluation? Coupon { get; init; }

    /// <summary>
    /// COD fee for the whole order = <see cref="CodFeePerSeller"/> x <see cref="CodSellerCount"/>: each seller's parcel is
    /// a separate cash-on-delivery shipment with its own fee. Added to the total only for cash on delivery.
    /// </summary>
    public decimal CodFee { get; init; }

    /// <summary>COD fee of one seller parcel (finance.MarketplaceConfig.CodFeeAmount).</summary>
    public decimal CodFeePerSeller { get; init; }

    /// <summary>Number of seller parcels the COD fee is charged for.</summary>
    public int CodSellerCount { get; init; }

    /// <summary>Buyers pay no delivery charge (sellers include shipping in the item price).</summary>
    public bool IsFreeDelivery { get; init; }

    public bool IsCodAvailable { get; init; }
    public string? CodUnavailableReason { get; init; }

    public int ItemCount => Lines.Sum(l => l.Qty);
}

public sealed class PricedLine
{
    public long VariantId { get; init; }
    public long ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string ProductSlug { get; init; } = string.Empty;
    public string? VariantText { get; init; }
    public string Sku { get; init; } = string.Empty;
    public string? ImageUrl { get; init; }
    public string? HsnCode { get; init; }
    public decimal GstRate { get; init; }
    public int CategoryId { get; init; }
    public long SellerId { get; init; }
    public string? SellerName { get; init; }
    public string? SellerSlug { get; init; }
    public bool IsCodAllowed { get; init; }
    public byte ReturnPolicyDays { get; init; }
    public decimal Mrp { get; init; }
    public decimal UnitPrice { get; init; }
    public int Qty { get; init; }

    /// <summary>UnitPrice x Qty.</summary>
    public decimal GrossTotal { get; init; }

    /// <summary>Coupon discount allocated to this line.</summary>
    public decimal Discount { get; set; }

    /// <summary>GrossTotal - Discount (what is paid for the line, GST included).</summary>
    public decimal LineTotal { get; set; }

    /// <summary>GST contained in LineTotal.</summary>
    public decimal TaxAmount { get; set; }

    public bool IsCouponEligible { get; set; }
}

public sealed class PricedSellerGroup
{
    public long SellerId { get; init; }
    public string? SellerName { get; init; }
    public string? SellerSlug { get; init; }

    /// <summary>Sub-order number suffix (1, 2 ...).</summary>
    public int Sequence { get; init; }

    public int ItemCount { get; init; }
    public decimal ItemsTotal { get; init; }
    public decimal PlatformDiscount { get; init; }
    public decimal SellerDiscount { get; init; }
    public decimal Discount => PlatformDiscount + SellerDiscount;

    /// <summary>Shipping charged for this seller's parcel.</summary>
    public decimal ShippingFee { get; init; }

    /// <summary>Shipping that a free-delivery coupon waived.</summary>
    public decimal ShippingWaived { get; init; }

    public decimal TaxTotal { get; init; }
    public decimal Total => ItemsTotal - Discount + ShippingFee;

    /// <summary>COD fee of this seller's parcel (charged only when the buyer pays cash on delivery).</summary>
    public decimal CodFee { get; init; }

    /// <summary>Amount still needed for free delivery from this seller (null when already free).</summary>
    public decimal? AddForFreeShipping { get; init; }
}

/// <summary>What happened with the coupon on the cart.</summary>
public sealed class CouponEvaluation
{
    public string Code { get; init; } = string.Empty;
    public int? CouponId { get; init; }
    public string? Title { get; init; }
    public CouponType? Type { get; init; }
    public CouponFunding? FundedBy { get; init; }
    public bool IsApplied { get; init; }

    /// <summary>Item discount plus waived shipping.</summary>
    public decimal Discount { get; init; }

    public string? Message { get; init; }
}

/// <summary>Shipping address copied into the checkout session and the order.</summary>
public sealed class AddressSnapshot
{
    public long PersonAddressId { get; init; }
    public string ContactName { get; init; } = string.Empty;
    public string ContactMobile { get; init; } = string.Empty;
    public string Line1 { get; init; } = string.Empty;
    public string? Line2 { get; init; }
    public string? Landmark { get; init; }
    public string City { get; init; } = string.Empty;
    public string StateName { get; init; } = string.Empty;
    public string StateCode { get; init; } = string.Empty;
    public string Pincode { get; init; } = string.Empty;
}

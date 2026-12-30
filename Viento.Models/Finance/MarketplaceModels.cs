namespace Viento.Models.Finance;

/// <summary>
/// finance.MarketplaceConfig (single row): the commercial rules admins change without a code change. Every rule applies
/// per seller order (one seller's parcel): an order from 2 sellers pays 2 COD fees, and each seller carries its own
/// commission, shipping, RTO and return charges.
/// </summary>
public sealed class MarketplaceSettings
{
    /// <summary>VIENTO's commission on a seller order's item value (platform default; seller/category rules still win).</summary>
    public decimal CommissionPercent { get; init; } = 10m;

    /// <summary>COD fee per seller parcel (order COD fee = this x number of sellers). Kept by VIENTO.</summary>
    public decimal CodFeeAmount { get; init; } = 35m;

    /// <summary>Share of the return pickup charge taken off the buyer's refund.</summary>
    public decimal CustomerReturnShippingSharePercent { get; init; } = 50m;

    /// <summary>Share of the return pickup charge charged to the seller.</summary>
    public decimal SellerReturnShippingSharePercent { get; init; } = 50m;

    /// <summary>Buyers pay no delivery charge (sellers include shipping in the item price).</summary>
    public bool FreeDeliveryForCustomers { get; init; } = true;

    /// <summary>RTO charge as a percent of the forward charge, when the courier reports no RTO rate.</summary>
    public decimal RtoChargePercentOfForward { get; init; } = 100m;

    public DateTime? UpdatedAt { get; init; }
    public long? UpdatedBy { get; init; }
    public byte[]? RowVer { get; init; }

    public static MarketplaceSettings Defaults { get; } = new();
}

/// <summary>GET/PUT admin/finance/marketplace-config.</summary>
public sealed class MarketplaceSettingsResponse
{
    public decimal CommissionPercent { get; init; }
    public decimal CodFeeAmount { get; init; }
    public decimal CustomerReturnShippingSharePercent { get; init; }
    public decimal SellerReturnShippingSharePercent { get; init; }
    public bool FreeDeliveryForCustomers { get; init; }
    public decimal RtoChargePercentOfForward { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public string? RowVersion { get; init; }
}

/// <summary>
/// Example: { "commissionPercent": 10, "codFeeAmount": 35, "customerReturnShippingSharePercent": 50,
/// "sellerReturnShippingSharePercent": 50, "freeDeliveryForCustomers": true, "rtoChargePercentOfForward": 100, "rowVersion": "..." }
/// </summary>
public sealed class SaveMarketplaceSettingsRequest
{
    public decimal CommissionPercent { get; init; }
    public decimal CodFeeAmount { get; init; }
    public decimal CustomerReturnShippingSharePercent { get; init; }
    public decimal SellerReturnShippingSharePercent { get; init; }
    public bool FreeDeliveryForCustomers { get; init; } = true;
    public decimal RtoChargePercentOfForward { get; init; } = 100m;
    public string? RowVersion { get; init; }
}

/// <summary>ordering.usp_SellerOrder_ListForShippingEstimate row: a parcel that still needs a forward rate quote.</summary>
public sealed class ShippingEstimateCandidate
{
    public long Id { get; init; }
    public long OrderId { get; init; }
    public long SellerId { get; init; }
    public string SubOrderNumber { get; init; } = string.Empty;
    public byte PaymentMethod { get; init; }
    public string DeliveryPincode { get; init; } = string.Empty;
    public int WeightGrams { get; init; }
    public decimal DeclaredValue { get; init; }
    public decimal CodAmount { get; init; }
}

/// <summary>ordering.usp_Return_SetShippingCost result.</summary>
public sealed class ReturnShippingCostRecord
{
    public long Id { get; init; }
    public decimal RefundAmount { get; init; }
    public decimal? ReverseShippingCost { get; init; }
    public decimal CustomerReturnShippingDeduction { get; init; }
    public decimal SellerReturnShippingDeduction { get; init; }
}

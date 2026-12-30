using System.Globalization;
using Viento.Models.Catalog;
using Viento.Models.Finance;
using Viento.Models.Ordering;
using Viento.Models.People;
using Viento.Models.Promotions;

namespace Viento.Services.Commerce;

/// <summary>A cart line to price: the live variant details and the quantity.</summary>
internal sealed record PricingLine(VariantLookupRecord Variant, int Qty);

/// <summary>The coupon to try, with its scope categories expanded to include sub-categories.</summary>
internal sealed record PricingCoupon(CouponData Data, IReadOnlySet<int> ScopeCategoryIds);

/// <summary>The delivery PIN code (null in the cart, before an address is chosen).</summary>
internal sealed record PricingDestination(string Pincode, PincodeInfo? Info);

/// <summary>
/// Prices a cart. Pure function (no I/O), used by the cart page, the checkout session and therefore the order, so the
/// three always agree. Rules:
/// - Prices include GST. GST in a line = LineTotal x rate / (100 + rate), rounded per line.
/// - A coupon applies to eligible lines only (seller coupons: that seller's lines; scope lists: matching categories,
///   products and sellers). MinOrderValue is checked against the eligible lines. The discount is shared out over the
///   eligible lines in proportion to their value; rounding differences go to the largest line, so the lines add up to
///   the discount exactly.
/// - Delivery: free for buyers when the marketplace setting FreeDeliveryForCustomers is on (sellers price shipping in).
///   Otherwise charged per seller parcel, free when that seller's items after discount reach the threshold. A
///   free-delivery coupon waives it for the parcels that contain eligible lines.
/// - COD fee: MarketplaceConfig.CodFeeAmount per seller parcel (x number of sellers).
/// - COD needs: COD enabled, every item allows COD, a known PIN code with COD, and total + COD fee within the limit.
/// </summary>
internal static class PricingEngine
{
    public static PricingResult Price(
        IReadOnlyList<PricingLine> input,
        PricingCoupon? coupon,
        string? couponCode,
        PricingDestination? destination,
        CheckoutOptions options,
        MarketplaceSettings market,
        DateTime nowUtc)
    {
        var lines = input.Select(i => new PricedLine
        {
            VariantId = i.Variant.VariantId,
            ProductId = i.Variant.ProductId,
            ProductName = i.Variant.ProductName,
            ProductSlug = i.Variant.ProductSlug,
            VariantText = i.Variant.VariantText,
            Sku = i.Variant.Sku,
            ImageUrl = i.Variant.ImageUrl,
            HsnCode = i.Variant.HsnCode,
            GstRate = i.Variant.GstRate,
            CategoryId = i.Variant.CategoryId,
            SellerId = i.Variant.SellerId,
            SellerName = i.Variant.SellerName,
            SellerSlug = i.Variant.SellerSlug,
            IsCodAllowed = i.Variant.IsCodAllowed,
            ReturnPolicyDays = i.Variant.ReturnPolicyDays,
            Mrp = i.Variant.Mrp,
            UnitPrice = i.Variant.SellingPrice,
            Qty = i.Qty,
            GrossTotal = Round(i.Variant.SellingPrice * i.Qty),
        }).ToList();

        // ---- Coupon
        var evaluation = EvaluateCoupon(lines, coupon, couponCode, nowUtc, out var itemDiscount, out var freeShipping);
        if (itemDiscount > 0) Allocate(lines.Where(l => l.IsCouponEligible).ToList(), itemDiscount);

        foreach (var l in lines)
        {
            l.LineTotal = l.GrossTotal - l.Discount;
            l.TaxAmount = l.GstRate <= 0 ? 0 : Round(l.LineTotal * l.GstRate / (100 + l.GstRate));
        }

        // ---- Seller parcels and delivery
        var platformFunded = coupon?.Data.Coupon.FundedBy != CouponFunding.Seller;
        var sellers = new List<PricedSellerGroup>();
        var sequence = 0;
        foreach (var g in lines.GroupBy(l => l.SellerId))
        {
            var items = g.Sum(l => l.GrossTotal);
            var discount = g.Sum(l => l.Discount);
            var net = items - discount;
            // Free delivery (marketplace setting): sellers include shipping in the item price, so the buyer pays 0.
            var fee = market.FreeDeliveryForCustomers || net >= options.FreeShippingThreshold ? 0m : Round(options.ShippingFeePerSeller);
            var waived = freeShipping && g.Any(l => l.IsCouponEligible) ? fee : 0m;
            sellers.Add(new PricedSellerGroup
            {
                SellerId = g.Key,
                SellerName = g.First().SellerName,
                SellerSlug = g.First().SellerSlug,
                Sequence = ++sequence,
                ItemCount = g.Sum(l => l.Qty),
                ItemsTotal = items,
                PlatformDiscount = platformFunded ? discount : 0m,
                SellerDiscount = platformFunded ? 0m : discount,
                ShippingFee = fee - waived,
                ShippingWaived = waived,
                TaxTotal = g.Sum(l => l.TaxAmount),
                CodFee = Round(market.CodFeeAmount),
                AddForFreeShipping = fee > 0 && waived == 0 ? options.FreeShippingThreshold - net : null,
            });
        }

        var itemsTotal = lines.Sum(l => l.GrossTotal);
        var discountTotal = lines.Sum(l => l.Discount);
        var shippingTotal = sellers.Sum(s => s.ShippingFee);
        var shippingDiscount = sellers.Sum(s => s.ShippingWaived);
        var grandTotal = itemsTotal - discountTotal + shippingTotal;

        if (evaluation is { IsApplied: true })
            evaluation = new CouponEvaluation
            {
                Code = evaluation.Code,
                CouponId = evaluation.CouponId,
                Title = evaluation.Title,
                Type = evaluation.Type,
                FundedBy = evaluation.FundedBy,
                IsApplied = true,
                Discount = discountTotal + shippingDiscount,
                Message = evaluation.Message,
            };

        // ---- Cash on delivery
        // One COD fee per seller parcel: 2 sellers = 2 cash-on-delivery shipments = 2 fees.
        var codFeePerSeller = Round(market.CodFeeAmount);
        var codFee = codFeePerSeller * sellers.Count;
        var codReason = CodUnavailableReason(lines, destination, options, grandTotal + codFee);

        return new PricingResult
        {
            Lines = lines,
            Sellers = sellers,
            MrpTotal = lines.Sum(l => Round(l.Mrp * l.Qty)),
            ItemsTotal = itemsTotal,
            DiscountTotal = discountTotal,
            ShippingTotal = shippingTotal,
            ShippingDiscount = shippingDiscount,
            TaxTotal = lines.Sum(l => l.TaxAmount),
            GrandTotal = grandTotal,
            Coupon = evaluation,
            CodFee = codFee,
            CodFeePerSeller = codFeePerSeller,
            CodSellerCount = sellers.Count,
            IsFreeDelivery = market.FreeDeliveryForCustomers,
            IsCodAvailable = codReason is null,
            CodUnavailableReason = codReason,
        };
    }

    private static CouponEvaluation? EvaluateCoupon(List<PricedLine> lines, PricingCoupon? coupon, string? code, DateTime now,
        out decimal itemDiscount, out bool freeShipping)
    {
        itemDiscount = 0;
        freeShipping = false;
        if (string.IsNullOrWhiteSpace(code) && coupon is null) return null;

        CouponEvaluation NotApplied(string message, CouponRecord? c = null) => new()
        {
            Code = c?.Code ?? code ?? string.Empty,
            CouponId = c?.Id,
            Title = c?.Title,
            Type = c?.Type,
            FundedBy = c?.FundedBy,
            IsApplied = false,
            Message = message,
        };

        if (coupon is null) return NotApplied("This coupon code is not valid.");
        var c = coupon.Data.Coupon;

        if (!c.IsActive) return NotApplied("This coupon is no longer active.", c);
        if (c.StartsAt > now) return NotApplied($"This coupon can be used from {ToIst(c.StartsAt):d MMM yyyy}.", c);
        if (c.EndsAt is { } ends && ends <= now) return NotApplied("This coupon has expired.", c);
        if (c.TotalLimit is { } total && c.UsedCount >= total) return NotApplied("This coupon has been fully redeemed.", c);
        if (c.PerUserLimit is { } perUser && c.UserUsedCount >= perUser)
            return NotApplied(perUser == 1 ? "You have already used this coupon." : $"You have already used this coupon {perUser} times.", c);

        foreach (var l in lines) l.IsCouponEligible = IsEligible(l, coupon);
        var eligible = lines.Where(l => l.IsCouponEligible).ToList();
        if (eligible.Count == 0)
            return NotApplied(c.FundedBy == CouponFunding.Seller && c.SellerName is not null
                ? $"This coupon is only for products sold by {c.SellerName}."
                : "This coupon does not apply to the items in your cart.", c);

        var eligibleTotal = eligible.Sum(l => l.GrossTotal);
        if (eligibleTotal < c.MinOrderValue)
            return NotApplied($"Add {Rupees(c.MinOrderValue - eligibleTotal)} more of eligible items to use this coupon.", c);

        switch (c.Type)
        {
            case CouponType.Flat:
                itemDiscount = Math.Min(Round(c.Value), eligibleTotal);
                break;
            case CouponType.Percent:
                itemDiscount = Round(eligibleTotal * c.Value / 100m);
                if (c.MaxDiscount is { } max) itemDiscount = Math.Min(itemDiscount, Round(max));
                break;
            case CouponType.FreeShipping:
                freeShipping = true;
                break;
        }

        return new CouponEvaluation
        {
            Code = c.Code,
            CouponId = c.Id,
            Title = c.Title,
            Type = c.Type,
            FundedBy = c.FundedBy,
            IsApplied = true,
            Discount = itemDiscount,
        };
    }

    private static bool IsEligible(PricedLine line, PricingCoupon coupon)
    {
        var d = coupon.Data;
        if (d.Coupon.FundedBy == CouponFunding.Seller && line.SellerId != d.Coupon.SellerId) return false;
        if (coupon.ScopeCategoryIds.Count > 0 && !coupon.ScopeCategoryIds.Contains(line.CategoryId)) return false;
        if (d.ProductIds.Count > 0 && !d.ProductIds.Contains(line.ProductId)) return false;
        if (d.SellerIds.Count > 0 && !d.SellerIds.Contains(line.SellerId)) return false;
        return true;
    }

    /// <summary>Shares a discount over the lines in proportion to their value, exact to the paisa.</summary>
    private static void Allocate(IReadOnlyList<PricedLine> lines, decimal discount)
    {
        var total = lines.Sum(l => l.GrossTotal);
        if (total <= 0) return;

        decimal given = 0;
        foreach (var l in lines)
        {
            l.Discount = Math.Min(l.GrossTotal, Math.Floor(discount * l.GrossTotal / total * 100m) / 100m);
            given += l.Discount;
        }

        // Rounding remainder (a few paise): largest lines first, never more than a line's value.
        var remainder = discount - given;
        foreach (var l in lines.OrderByDescending(x => x.GrossTotal).ThenBy(x => x.VariantId))
        {
            if (remainder <= 0) break;
            var room = l.GrossTotal - l.Discount;
            var add = Math.Min(room, remainder);
            l.Discount += add;
            remainder -= add;
        }
    }

    private static string? CodUnavailableReason(List<PricedLine> lines, PricingDestination? destination, CheckoutOptions options, decimal codTotal)
    {
        if (!options.CodEnabled) return "Cash on delivery is not available right now.";
        var blocked = lines.FirstOrDefault(l => !l.IsCodAllowed);
        if (blocked is not null) return $"Cash on delivery is not available for {blocked.ProductName}.";
        if (destination is null) return "Choose a delivery address to check cash on delivery.";
        if (destination.Info is null) return $"Cash on delivery is not available for PIN code {destination.Pincode} yet.";
        if (!destination.Info.IsCodAvailable) return $"Cash on delivery is not available for PIN code {destination.Pincode}.";
        if (codTotal > options.CodMaxOrderValue) return $"Cash on delivery is available for orders up to {Rupees(options.CodMaxOrderValue)}.";
        return null;
    }

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");

    public static string Rupees(decimal value) =>
        "₹" + (value == Math.Floor(value) ? value.ToString("#,##0", India) : value.ToString("#,##0.00", India));

    public static DateTime ToIst(DateTime utc) => utc.AddMinutes(330);

    /// <summary>"₹100 off", "10% off up to ₹500", "Free delivery" (+ minimum order).</summary>
    public static string Summary(CouponType type, decimal value, decimal? maxDiscount, decimal minOrderValue)
    {
        var text = type switch
        {
            CouponType.Flat => $"{Rupees(value)} off",
            CouponType.Percent => maxDiscount is { } max ? $"{value:0.##}% off up to {Rupees(max)}" : $"{value:0.##}% off",
            _ => "Free delivery",
        };
        return minOrderValue > 0 ? $"{text} on {Rupees(minOrderValue)}+" : text;
    }
}

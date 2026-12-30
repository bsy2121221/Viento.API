using System.Text.Json;
using Viento.Models.Catalog;
using Viento.Models.Finance;

namespace Viento.Services.Finance;

/// <summary>The commission that applies to one order line, and where it came from.</summary>
public sealed record CommissionChoice(decimal Percent, string Source, int? RuleId);

/// <summary>
/// Picks the commission rule for a line: the most specific rule active on the order date
/// (seller + category > seller > category, nearest in the tree > category CommissionPercent > default rule > config).
/// </summary>
public sealed class CommissionResolver
{
    private readonly IReadOnlyList<CommissionRuleRecord> _rules;
    private readonly Dictionary<int, CategoryRecord> _categories;
    private readonly decimal _fallbackPercent;
    private readonly decimal? _platformPercent;

    /// <param name="platformPercent">finance.MarketplaceConfig.CommissionPercent: the platform default. When set it replaces the
    /// Default rule (seller and category rules still win).</param>
    public CommissionResolver(IReadOnlyList<CommissionRuleRecord> rules, IEnumerable<CategoryRecord> categories, decimal fallbackPercent,
        decimal? platformPercent = null)
    {
        _rules = rules.Where(r => r.IsActive).ToList();
        _categories = categories.ToDictionary(c => c.Id);
        _fallbackPercent = fallbackPercent;
        _platformPercent = platformPercent;
    }

    private IEnumerable<CommissionRuleRecord> InForce(DateTime at) =>
        _rules.Where(r => r.EffectiveFrom <= at && (r.EffectiveTo is null || r.EffectiveTo > at));

    /// <summary>The category and its parents, nearest first.</summary>
    private IEnumerable<int> Chain(int? categoryId)
    {
        var guard = 0;
        while (categoryId is int id && guard++ < 10)
        {
            yield return id;
            categoryId = _categories.TryGetValue(id, out var c) ? c.ParentId : null;
        }
    }

    public CommissionChoice ForLine(long sellerId, int? categoryId, DateTime placedAt)
    {
        var rules = InForce(placedAt).ToList();
        var chain = Chain(categoryId).ToList();

        foreach (var id in chain)
        {
            var r = rules.FirstOrDefault(x => x.Scope == CommissionScope.Seller && x.SellerId == sellerId && x.CategoryId == id);
            if (r is not null) return new CommissionChoice(r.Percent, $"Seller rule for {r.CategoryName ?? "category"}", r.Id);
        }

        var seller = rules.FirstOrDefault(x => x.Scope == CommissionScope.Seller && x.SellerId == sellerId && x.CategoryId is null);
        if (seller is not null) return new CommissionChoice(seller.Percent, "Seller rule", seller.Id);

        foreach (var id in chain)
        {
            var r = rules.FirstOrDefault(x => x.Scope == CommissionScope.Category && x.CategoryId == id);
            if (r is not null) return new CommissionChoice(r.Percent, $"Category rule ({r.CategoryName})", r.Id);
        }

        foreach (var id in chain)
            if (_categories.TryGetValue(id, out var c) && c.CommissionPercent is decimal pct)
                return new CommissionChoice(pct, $"Category default ({c.Name})", null);

        if (_platformPercent is decimal platform) return new CommissionChoice(platform, "Platform commission (marketplace settings)", null);

        var def = rules.FirstOrDefault(x => x.Scope == CommissionScope.Default);
        return def is not null
            ? new CommissionChoice(def.Percent, "Default rule", def.Id)
            : new CommissionChoice(_fallbackPercent, "Default (configuration)", null);
    }

    /// <summary>Fixed fee per seller order: from the seller rule (without category), else the default rule.</summary>
    public decimal FixedFee(long sellerId, DateTime placedAt)
    {
        var rules = InForce(placedAt).ToList();
        var seller = rules.FirstOrDefault(x => x.Scope == CommissionScope.Seller && x.SellerId == sellerId && x.CategoryId is null);
        if (seller is not null) return seller.FixedFee;
        return rules.FirstOrDefault(x => x.Scope == CommissionScope.Default)?.FixedFee ?? 0m;
    }
}

/// <summary>
/// Calculates the seller ledger entries of one delivered seller order (no I/O, so it can be unit tested):
/// <list type="bullet">
/// <item>Sale (+): what the buyer paid for the delivered lines plus the VIENTO-funded discount on them (VIENTO pays its
/// own coupons; seller coupons reduce the seller's sale).</item>
/// <item>Refund (-): the refunded quantity of returns (what the buyer got back, plus the VIENTO discount share).</item>
/// <item>Commission (-): the line's commission percent on its net value (sale - refund), plus the fixed fee.</item>
/// <item>GST on commission (-): <see cref="FinanceOptions.CommissionGstPercent"/> of the commission.</item>
/// <item>TCS (-): <see cref="FinanceOptions.TcsPercent"/> of the net taxable value (net value paid by the buyer, excluding GST).</item>
/// <item>Shipping (+): the buyer's delivery fee, only when the seller shipped the parcel themselves.</item>
/// </list>
/// Cancelled lines are ignored (nothing was sold).
/// </summary>
public static class PostingCalculator
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static SellerOrderPostingWrite Calculate(
        PostingCandidateRecord so,
        IReadOnlyList<PostingLineRecord> lines,
        IReadOnlyDictionary<long, PostingRefundRecord> refunds,
        CommissionResolver commission,
        FinanceOptions options)
    {
        var details = new List<PostingLineDetail>();
        decimal sale = 0, refund = 0, taxable = 0, lineCommission = 0;

        // RTO: the parcel never reached the buyer, so nothing was sold: no sale, no commission, no TCS. Only the courier
        // charges are taken from the seller (forward + RTO, 100%).
        foreach (var line in lines.Where(l => l.Status != 8 && !so.IsRto))
        {
            var platformShare = so.DiscountTotal > 0 ? Round(line.Discount * so.PlatformDiscount / so.DiscountTotal) : 0m;
            var saleValue = line.LineTotal + platformShare;

            refunds.TryGetValue(line.Id, out var r);
            var refundedQty = Math.Min(r?.Qty ?? 0, line.Qty);
            var buyerRefund = Math.Min(r?.RefundAmount ?? 0m, line.LineTotal);
            var refundValue = refundedQty == 0 && buyerRefund == 0
                ? 0m
                : Math.Min(saleValue, buyerRefund + Round(platformShare * refundedQty / line.Qty));
            var netValue = saleValue - refundValue;

            var keptPaid = line.LineTotal - buyerRefund;
            var keptTax = line.LineTotal == 0 ? 0m : Round(line.TaxAmount * keptPaid / line.LineTotal);
            var lineTaxable = Math.Max(0m, keptPaid - keptTax);

            var choice = commission.ForLine(so.SellerId, line.CategoryId, so.PlacedAt);
            var c = Round(netValue * choice.Percent / 100m);

            sale += saleValue;
            refund += refundValue;
            taxable += lineTaxable;
            lineCommission += c;
            details.Add(new PostingLineDetail
            {
                OrderItemId = line.Id,
                Product = string.IsNullOrWhiteSpace(line.VariantText) ? line.ProductName : $"{line.ProductName} ({line.VariantText})",
                Sku = line.Sku,
                Qty = line.Qty,
                RefundedQty = refundedQty,
                SaleValue = saleValue,
                PlatformDiscount = platformShare,
                RefundValue = refundValue,
                NetValue = netValue,
                TaxableValue = lineTaxable,
                CommissionPercent = choice.Percent,
                CommissionSource = choice.Source,
                Commission = c,
            });
        }

        var net = sale - refund;
        var fixedFee = net > 0 ? commission.FixedFee(so.SellerId, so.PlacedAt) : 0m;
        var totalCommission = lineCommission + fixedFee;
        var commissionGst = Round(totalCommission * options.CommissionGstPercent / 100m);
        var tcs = Round(taxable * options.TcsPercent / 100m);
        var shipping = so.IsSelfShipped && !so.IsRto ? so.ShippingFee : 0m;

        // Per-parcel courier charges (each seller's parcel is booked and charged on its own).
        var forwardShipping = Round(Math.Max(0m, so.ForwardShippingCost));
        var rtoShipping = so.IsRto ? Round(Math.Max(0m, so.RtoShippingCost)) : 0m;
        var returnShipping = so.IsRto ? 0m : Round(Math.Max(0m, so.SellerReturnShippingDeduction));

        var payable = sale - refund - totalCommission - commissionGst - tcs + shipping - forwardShipping - rtoShipping - returnShipping;

        var units = lines.Where(l => l.Status != 8).Sum(l => l.Qty);
        var entries = new List<LedgerEntryWrite>();
        void Add(LedgerEntryType type, decimal amount, string text)
        {
            if (amount != 0) entries.Add(new LedgerEntryWrite(type, amount, text));
        }

        Add(LedgerEntryType.Sale, sale, $"Sale {so.SubOrderNumber} ({units} item{(units == 1 ? "" : "s")})");
        Add(LedgerEntryType.Refund, -refund, $"Returns refunded on {so.SubOrderNumber}");
        Add(LedgerEntryType.Commission, -totalCommission, CommissionText(details, fixedFee, so.SubOrderNumber));
        Add(LedgerEntryType.CommissionGst, -commissionGst, $"GST {options.CommissionGstPercent:0.##}% on commission ({so.SubOrderNumber})");
        Add(LedgerEntryType.Tcs, -tcs, $"TCS {options.TcsPercent:0.##}% on taxable value {taxable:0.00} ({so.SubOrderNumber})");
        Add(LedgerEntryType.ShippingFee, shipping, $"Delivery fee for self-shipped {so.SubOrderNumber}");
        Add(LedgerEntryType.ForwardShipping, -forwardShipping, $"Courier charge for {so.SubOrderNumber} (100% of the parcel's shipping)");
        Add(LedgerEntryType.RtoShipping, -rtoShipping, $"RTO charge for {so.SubOrderNumber} (not delivered, returned to you)");
        Add(LedgerEntryType.ReturnShipping, -returnShipping, $"Your share of the return pickup charge on {so.SubOrderNumber}");

        return new SellerOrderPostingWrite
        {
            SellerOrderId = so.Id,
            SellerId = so.SellerId,
            OrderId = so.OrderId,
            OrderNumber = so.OrderNumber,
            SubOrderNumber = so.SubOrderNumber,
            PlacedAt = so.PlacedAt,
            DeliveredAt = so.DeliveredAt,
            ReturnWindowEndAt = so.ReturnWindowEndAt,
            SaleAmount = sale,
            RefundAmount = refund,
            TaxableValue = taxable,
            Commission = totalCommission,
            CommissionGst = commissionGst,
            Tcs = tcs,
            ShippingCredit = shipping,
            NetAmount = payable,
            CodFeeAmount = so.CodFeeAmount,
            ForwardShippingDeduction = forwardShipping,
            RtoShippingDeduction = rtoShipping,
            ReturnShippingDeduction = returnShipping,
            IsRto = so.IsRto,
            TcsPercent = options.TcsPercent,
            AvailableOn = so.ReturnWindowEndAt.AddDays(options.SettlementDelayDays),
            Detail = JsonSerializer.Serialize(details, Json),
            Entries = entries,
        };
    }

    private static string CommissionText(IReadOnlyList<PostingLineDetail> lines, decimal fixedFee, string subOrderNumber)
    {
        var rates = lines.Select(l => l.CommissionPercent).Distinct().OrderBy(p => p).Select(p => $"{p:0.##}%");
        var text = $"Commission {string.Join(" / ", rates)} on {subOrderNumber}";
        return fixedFee > 0 ? $"{text} + fixed fee {fixedFee:0.00}" : text;
    }

    public static IReadOnlyList<PostingLineDetail> ReadDetail(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<PostingLineDetail>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

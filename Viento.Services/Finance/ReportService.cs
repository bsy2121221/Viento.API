using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.DataAccess.IRepositories.Finance;
using Viento.Models.Common;
using Viento.Models.Reporting;
using Viento.Models.Sellers;

namespace Viento.Services.Finance;

/// <summary>Admin dashboards and reports (reports.view) and the seller dashboard. Reports can also be downloaded as CSV.</summary>
public interface IReportService
{
    Task<AdminDashboardResponse> AdminDashboardAsync(ReportQuery query, CancellationToken cancellationToken = default);
    Task<SalesReportResponse> SalesAsync(ReportQuery query, CancellationToken cancellationToken = default);
    Task<ListReportResponse<TopProductRecord>> TopProductsAsync(ReportQuery query, CancellationToken cancellationToken = default);
    Task<ListReportResponse<TopSellerRecord>> TopSellersAsync(ReportQuery query, CancellationToken cancellationToken = default);
    Task<ReturnsReportResponse> ReturnsAsync(ReportQuery query, CancellationToken cancellationToken = default);
    Task<ReconciliationResponse> ReconciliationAsync(ReportQuery query, CancellationToken cancellationToken = default);
    Task<SellerPayablesResponse> SellerPayablesAsync(ReportQuery query, CancellationToken cancellationToken = default);

    /// <summary>The report as a CSV file. report: sales, top-products, top-sellers, returns, reconciliation, seller-payables.</summary>
    Task<Result<FileDownload>> CsvAsync(string report, ReportQuery query, CancellationToken cancellationToken = default);

    Task<Result<SellerSalesDashboardResponse>> SellerDashboardAsync(long userId, ReportQuery query, CancellationToken cancellationToken = default);
    Task<Result<SalesReportResponse>> SellerSalesAsync(long userId, ReportQuery query, CancellationToken cancellationToken = default);
    Task<Result<ListReportResponse<TopProductRecord>>> SellerTopProductsAsync(long userId, ReportQuery query, CancellationToken cancellationToken = default);
    Task<Result<FileDownload>> SellerSalesCsvAsync(long userId, ReportQuery query, CancellationToken cancellationToken = default);
}

internal sealed partial class ReportService(
    IReportingRepository reports,
    IInventoryRepository inventory,
    IFinanceService finance,
    IClock clock,
    IOptions<FinanceOptions> options) : IReportService
{
    private readonly FinanceOptions _o = options.Value;

    private ReportPeriod Period(ReportQuery q, int defaultDays = 30) =>
        ReportPeriods.Resolve(q.From, q.To, defaultDays, clock.UtcNow, _o.UtcOffsetMinutes, _o.MaxReportDays);

    private static int Top(ReportQuery q, int fallback = 20) => Math.Clamp(q.Top ?? fallback, 1, 200);

    // ---------------------------------------------------------------- Admin

    public async Task<AdminDashboardResponse> AdminDashboardAsync(ReportQuery query, CancellationToken cancellationToken = default)
    {
        var p = Period(query);
        var d = await reports.AdminDashboardAsync(p.FromUtc, p.ToUtc, _o.UtcOffsetMinutes, cancellationToken);
        var daily = d.Daily.ToDictionary(x => DateOnly.FromDateTime(x.Day));
        return new AdminDashboardResponse
        {
            Period = p,
            Kpis = d.Kpis,
            Daily = Days(p).Select(day => daily.TryGetValue(day, out var x)
                ? new DailyPoint { Day = day, Orders = x.Orders, Amount = x.Gmv }
                : new DailyPoint { Day = day }).ToList(),
            OrderStatuses = d.Statuses.Select(s => new LabelledCount { Key = StatusKey(s.Status), Label = StatusLabel(s.Status), Count = s.Count }).ToList(),
            PaymentMethods = d.PaymentMethods.Select(m => new LabelledCount
            {
                Key = m.PaymentMethod == 1 ? "cod" : "online",
                Label = m.PaymentMethod == 1 ? "Cash on delivery" : "Online",
                Count = m.Orders,
                Amount = m.Amount,
            }).ToList(),
            TopProducts = d.TopProducts,
            TopSellers = d.TopSellers,
            Queue = d.Queue,
        };
    }

    public async Task<SalesReportResponse> SalesAsync(ReportQuery query, CancellationToken cancellationToken = default)
    {
        var p = Period(query);
        var days = await reports.SalesDailyAsync(p.FromUtc, p.ToUtc, query.SellerId, _o.UtcOffsetMinutes, cancellationToken);
        return new SalesReportResponse { Period = p, Days = days, Totals = Sum(days) };
    }

    public async Task<ListReportResponse<TopProductRecord>> TopProductsAsync(ReportQuery query, CancellationToken cancellationToken = default)
    {
        var p = Period(query);
        var sort = string.Equals(query.SortBy, "units", StringComparison.OrdinalIgnoreCase) ? "units" : null;
        return new ListReportResponse<TopProductRecord>
        {
            Period = p,
            Items = await reports.TopProductsAsync(p.FromUtc, p.ToUtc, query.SellerId, Top(query), sort, cancellationToken),
        };
    }

    public async Task<ListReportResponse<TopSellerRecord>> TopSellersAsync(ReportQuery query, CancellationToken cancellationToken = default)
    {
        var p = Period(query);
        return new ListReportResponse<TopSellerRecord> { Period = p, Items = await reports.TopSellersAsync(p.FromUtc, p.ToUtc, Top(query), cancellationToken) };
    }

    public async Task<ReturnsReportResponse> ReturnsAsync(ReportQuery query, CancellationToken cancellationToken = default)
    {
        var p = Period(query);
        var d = await reports.ReturnsAsync(p.FromUtc, p.ToUtc, query.SellerId, cancellationToken);
        foreach (var r in d.Reasons) r.Label = ReasonLabel(r.ReasonCode);
        return new ReturnsReportResponse { Period = p, Totals = d.Totals, Reasons = d.Reasons, Categories = d.Categories, Sellers = d.Sellers };
    }

    public async Task<ReconciliationResponse> ReconciliationAsync(ReportQuery query, CancellationToken cancellationToken = default)
    {
        var p = Period(query, 7);
        var d = await reports.ReconciliationAsync(p.FromUtc, p.ToUtc, _o.UtcOffsetMinutes, _o.CodRemitDays, cancellationToken);
        return new ReconciliationResponse
        {
            Period = p,
            Totals = d.Totals,
            IsBalanced = d.Totals.CapturedAmount == d.Totals.OnlineOrdersAmount && d.Payments.All(x => x.Issue is null),
            Days = d.Days,
            Payments = d.Payments,
            Exceptions = d.Exceptions,
        };
    }

    public async Task<SellerPayablesResponse> SellerPayablesAsync(ReportQuery query, CancellationToken cancellationToken = default)
    {
        var p = Period(query);
        var (sellers, totals) = await reports.SellerPayablesAsync(p.FromUtc, p.ToUtc, query.SellerId, cancellationToken);
        return new SellerPayablesResponse { Period = p, Sellers = sellers, Totals = totals };
    }

    public async Task<Result<FileDownload>> CsvAsync(string report, ReportQuery query, CancellationToken cancellationToken = default)
    {
        var p = Period(query);
        byte[] bytes;
        switch ((report ?? string.Empty).ToLowerInvariant())
        {
            case "sales":
                bytes = SalesCsv((await SalesAsync(query, cancellationToken)).Days);
                break;
            case "top-products":
                bytes = Csv.Build(["Product id", "Product", "Seller", "Orders", "Units", "Revenue", "Units returned"],
                    (await TopProductsAsync(query, cancellationToken)).Items.Select(x =>
                        (IReadOnlyList<object?>)[x.ProductId, x.ProductName, x.SellerName, x.Orders, x.Units, x.Revenue, x.ReturnedUnits]));
                break;
            case "top-sellers":
                bytes = Csv.Build(["Seller code", "Store", "Orders", "Delivered", "Cancelled", "RTO", "Returns", "Units", "GMV", "Rating"],
                    (await TopSellersAsync(query, cancellationToken)).Items.Select(x =>
                        (IReadOnlyList<object?>)[x.SellerCode, x.SellerName, x.Orders, x.Delivered, x.Cancelled, x.Rto, x.Returns, x.Units, x.Gmv, x.Rating]));
                break;
            case "returns":
            {
                var r = await ReturnsAsync(query, cancellationToken);
                bytes = Csv.Build(["Reason", "Requests", "Exchanges", "Units", "Refund value"],
                    r.Reasons.Select(x => (IReadOnlyList<object?>)[x.Label ?? x.ReasonCode, x.Requests, x.Exchanges, x.Units, x.RefundValue]));
                break;
            }
            case "reconciliation":
            {
                var r = await ReconciliationAsync(query, cancellationToken);
                bytes = Csv.Build(["Captured at", "Gateway", "Gateway payment id", "Method", "Amount", "Order", "Order total", "Issue"],
                    r.Payments.Select(x => (IReadOnlyList<object?>)
                        [x.CapturedAt.AddMinutes(_o.UtcOffsetMinutes), x.Gateway, x.GatewayPaymentId, x.Method, x.Amount, x.OrderNumber, x.OrderTotal, x.Issue]));
                p = r.Period;
                break;
            }
            case "seller-payables":
                bytes = Csv.Build(["Seller code", "Store", "Legal name", "GSTIN", "GST state", "Orders", "Sales", "Refunds", "Net sales", "Net taxable value",
                        "Commission", "GST on commission", "TCS", "Shipping credit", "Net payable"],
                    (await SellerPayablesAsync(query, cancellationToken)).Sellers.Select(x => (IReadOnlyList<object?>)
                        [x.SellerCode, x.SellerName, x.LegalName, x.Gstin, x.GstStateCode, x.Orders, x.Sales, x.Refunds, x.NetSales, x.TaxableValue,
                         x.Commission, x.CommissionGst, x.Tcs, x.ShippingCredit, x.NetPayable]));
                break;
            default:
                return Error.NotFound("Reporting.UnknownReport", "Unknown report.");
        }
        return new FileDownload(new MemoryStream(bytes), "text/csv", $"VIENTO-{SafeName().Replace(report!, "")}-{p.From:yyyyMMdd}-{p.To:yyyyMMdd}.csv");
    }

    // ---------------------------------------------------------------- Seller

    public async Task<Result<SellerSalesDashboardResponse>> SellerDashboardAsync(long userId, ReportQuery query, CancellationToken cancellationToken = default)
    {
        var seller = await finance.SellerIdAsync(userId, cancellationToken);
        if (seller.IsFailure) return seller.Error;
        var p = Period(query);
        var d = await reports.SellerDashboardAsync(seller.Value, p.FromUtc, p.ToUtc, _o.UtcOffsetMinutes, cancellationToken);
        var payouts = await finance.MyBalanceAsync(userId, cancellationToken);
        var stock = await inventory.GetSummaryAsync(seller.Value, cancellationToken);
        var daily = d.Daily.ToDictionary(x => DateOnly.FromDateTime(x.Day));
        return new SellerSalesDashboardResponse
        {
            Period = p,
            Kpis = d.Kpis,
            Daily = Days(p).Select(day => daily.TryGetValue(day, out var x)
                ? new DailyPoint { Day = day, Orders = x.Orders, Amount = x.Sales }
                : new DailyPoint { Day = day }).ToList(),
            Queue = d.Queue,
            TopProducts = d.TopProducts,
            Payouts = payouts.IsSuccess ? payouts.Value : new Models.Finance.SellerBalanceResponse(),
            LowStockCount = stock.LowStockCount,
            OutOfStockCount = stock.OutOfStockCount,
        };
    }

    public async Task<Result<SalesReportResponse>> SellerSalesAsync(long userId, ReportQuery query, CancellationToken cancellationToken = default)
    {
        var seller = await finance.SellerIdAsync(userId, cancellationToken);
        if (seller.IsFailure) return seller.Error;
        return await SalesAsync(Scoped(query, seller.Value), cancellationToken);
    }

    public async Task<Result<ListReportResponse<TopProductRecord>>> SellerTopProductsAsync(long userId, ReportQuery query,
        CancellationToken cancellationToken = default)
    {
        var seller = await finance.SellerIdAsync(userId, cancellationToken);
        if (seller.IsFailure) return seller.Error;
        return await TopProductsAsync(Scoped(query, seller.Value), cancellationToken);
    }

    public async Task<Result<FileDownload>> SellerSalesCsvAsync(long userId, ReportQuery query, CancellationToken cancellationToken = default)
    {
        var sales = await SellerSalesAsync(userId, query, cancellationToken);
        if (sales.IsFailure) return sales.Error;
        var s = sales.Value;
        return new FileDownload(new MemoryStream(SalesCsv(s.Days)), "text/csv", $"VIENTO-my-sales-{s.Period.From:yyyyMMdd}-{s.Period.To:yyyyMMdd}.csv");
    }

    // ---------------------------------------------------------------- Helpers

    /// <summary>The seller only ever sees their own numbers, whatever sellerId the request carried.</summary>
    private static ReportQuery Scoped(ReportQuery q, long sellerId) => new()
    {
        From = q.From,
        To = q.To,
        SellerId = sellerId,
        Top = q.Top,
        SortBy = q.SortBy,
        Format = q.Format,
    };

    private static IEnumerable<DateOnly> Days(ReportPeriod p)
    {
        for (var d = p.From; d <= p.To; d = d.AddDays(1)) yield return d;
    }

    private static byte[] SalesCsv(IReadOnlyList<SalesDayRecord> days) =>
        Csv.Build(["Date", "Orders", "Units", "Items value", "Discount", "Shipping", "COD fee", "GMV", "GST included", "Cancelled", "Returned",
                "Net sales", "COD orders"],
            days.Select(d => (IReadOnlyList<object?>)
                [DateOnly.FromDateTime(d.Day), d.Orders, d.Units, d.ItemsValue, d.Discount, d.Shipping, d.CodFee, d.Gmv, d.Tax, d.Cancelled,
                 d.Returned, d.NetSales, d.CodOrders]));

    private static SalesDayRecord Sum(IReadOnlyList<SalesDayRecord> days) => new()
    {
        Orders = days.Sum(d => d.Orders),
        Units = days.Sum(d => d.Units),
        ItemsValue = days.Sum(d => d.ItemsValue),
        Discount = days.Sum(d => d.Discount),
        Shipping = days.Sum(d => d.Shipping),
        CodFee = days.Sum(d => d.CodFee),
        Gmv = days.Sum(d => d.Gmv),
        Tax = days.Sum(d => d.Tax),
        Cancelled = days.Sum(d => d.Cancelled),
        Returned = days.Sum(d => d.Returned),
        NetSales = days.Sum(d => d.NetSales),
        CodOrders = days.Sum(d => d.CodOrders),
    };

    private static string StatusKey(byte status) => status switch
    {
        1 => "placed", 2 => "confirmed", 3 => "packed", 4 => "readyToShip", 5 => "shipped", 6 => "outForDelivery", 7 => "delivered",
        8 => "cancelled", 9 => "returnRequested", 10 => "returned", 11 => "rto", _ => status.ToString(),
    };

    private static string StatusLabel(byte status) => status switch
    {
        1 => "Placed", 2 => "Confirmed", 3 => "Packed", 4 => "Ready to ship", 5 => "Shipped", 6 => "Out for delivery", 7 => "Delivered",
        8 => "Cancelled", 9 => "Return requested", 10 => "Returned", 11 => "Returned to seller (RTO)", _ => status.ToString(),
    };

    private static string ReasonLabel(string code) => code switch
    {
        "damaged" => "Arrived damaged",
        "defective" => "Defective / not working",
        "wrongItem" => "Wrong item sent",
        "notAsDescribed" => "Not as described",
        "sizeIssue" => "Size or fit",
        "qualityIssue" => "Quality not as expected",
        "missingParts" => "Missing parts",
        "changedMind" => "Changed mind",
        _ => "Other",
    };

    [GeneratedRegex("[^a-z0-9-]")]
    private static partial Regex SafeName();
}

namespace Viento.Models.Reporting;

/// <summary>
/// Report period: from / to are dates (yyyy-MM-dd) in India time, both inclusive. Default: the last 30 days.
/// format: json (default) or csv (download).
/// </summary>
public sealed class ReportQuery
{
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public long? SellerId { get; init; }
    public int? Top { get; init; }

    /// <summary>Top products: revenue (default) or units.</summary>
    public string? SortBy { get; init; }

    public string? Format { get; init; }
}

/// <summary>The resolved period of a report (UTC instants and the local dates they stand for).</summary>
public sealed class ReportPeriod
{
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public DateTime FromUtc { get; init; }
    public DateTime ToUtc { get; init; }
}

// ---------------------------------------------------------------- Admin dashboard

public sealed class AdminKpiRecord
{
    public int Orders { get; init; }
    public int Units { get; init; }
    public decimal Gmv { get; init; }
    public decimal CancelledValue { get; init; }
    public decimal ReturnedValue { get; init; }
    public decimal NetSales { get; init; }
    public decimal AverageOrderValue { get; init; }
    public int Buyers { get; init; }
    public int NewBuyers { get; init; }
    public int ActiveSellers { get; init; }
    public int DeliveredUnits { get; init; }
    public int ReturnedUnits { get; init; }
    public decimal ReturnRatePercent { get; init; }
    public decimal CommissionEarned { get; init; }
    public decimal TcsCollected { get; init; }
}

public sealed class DailyOrdersRecord
{
    public DateTime Day { get; init; }
    public int Orders { get; init; }
    public decimal Gmv { get; init; }
}

public sealed class StatusCountRecord
{
    public byte Status { get; init; }
    public int Count { get; init; }
}

public sealed class PaymentMethodSplitRecord
{
    public byte PaymentMethod { get; init; }
    public int Orders { get; init; }
    public decimal Amount { get; init; }
}

public sealed class TopProductRecord
{
    public long ProductId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string? ProductSlug { get; init; }
    public string? ImageUrl { get; init; }
    public long? SellerId { get; init; }
    public string? SellerName { get; init; }
    public int Orders { get; init; }
    public int Units { get; init; }
    public decimal Revenue { get; init; }
    public int ReturnedUnits { get; init; }
}

public sealed class TopSellerRecord
{
    public long SellerId { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string? SellerName { get; init; }
    public decimal? Rating { get; init; }
    public bool IsOfficialStore { get; init; }
    public int Orders { get; init; }
    public int Cancelled { get; init; }
    public int Rto { get; init; }
    public int Delivered { get; init; }
    public int Units { get; init; }
    public decimal Gmv { get; init; }
    public int Returns { get; init; }
}

public sealed class AdminWorkQueueRecord
{
    public int SellersToReview { get; init; }
    public int ProductsToApprove { get; init; }
    public int OrdersAwaitingAcceptance { get; init; }
    public int OpenReturns { get; init; }
    public int RefundsToProcess { get; init; }
    public int PaidNotPlaced { get; init; }
    public int OpenTickets { get; init; }
    public int ReviewsToModerate { get; init; }
    public int SettlementsToPay { get; init; }
    public decimal SettlementsToPayAmount { get; init; }
    public decimal CodNotRemitted { get; init; }
}

public sealed class LabelledCount
{
    public string Key { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public int Count { get; init; }
    public decimal Amount { get; init; }
}

public sealed class DailyPoint
{
    public DateOnly Day { get; init; }
    public int Orders { get; init; }
    public decimal Amount { get; init; }
}

public sealed class AdminDashboardResponse
{
    public ReportPeriod Period { get; init; } = new();
    public AdminKpiRecord Kpis { get; init; } = new();
    public IReadOnlyList<DailyPoint> Daily { get; init; } = [];
    public IReadOnlyList<LabelledCount> OrderStatuses { get; init; } = [];
    public IReadOnlyList<LabelledCount> PaymentMethods { get; init; } = [];
    public IReadOnlyList<TopProductRecord> TopProducts { get; init; } = [];
    public IReadOnlyList<TopSellerRecord> TopSellers { get; init; } = [];
    public AdminWorkQueueRecord Queue { get; init; } = new();
}

public sealed record AdminDashboardData(
    AdminKpiRecord Kpis,
    IReadOnlyList<DailyOrdersRecord> Daily,
    IReadOnlyList<StatusCountRecord> Statuses,
    IReadOnlyList<PaymentMethodSplitRecord> PaymentMethods,
    IReadOnlyList<TopProductRecord> TopProducts,
    IReadOnlyList<TopSellerRecord> TopSellers,
    AdminWorkQueueRecord Queue);

// ---------------------------------------------------------------- Sales

public sealed class SalesDayRecord
{
    public DateTime Day { get; init; }
    public int Orders { get; init; }
    public int Units { get; init; }
    public decimal ItemsValue { get; init; }
    public decimal Discount { get; init; }
    public decimal Shipping { get; init; }
    public decimal CodFee { get; init; }
    public decimal Gmv { get; init; }
    public decimal Tax { get; init; }
    public decimal Cancelled { get; init; }
    public decimal Returned { get; init; }
    public decimal NetSales { get; init; }
    public int CodOrders { get; init; }
}

public sealed class SalesReportResponse
{
    public ReportPeriod Period { get; init; } = new();
    public IReadOnlyList<SalesDayRecord> Days { get; init; } = [];
    public SalesDayRecord Totals { get; init; } = new();
}

public sealed class ListReportResponse<T>
{
    public ReportPeriod Period { get; init; } = new();
    public IReadOnlyList<T> Items { get; init; } = [];
}

// ---------------------------------------------------------------- Returns

public sealed class ReturnsTotalsRecord
{
    public int Requests { get; init; }
    public int Returns { get; init; }
    public int Exchanges { get; init; }
    public int Rejected { get; init; }
    public int CancelledByBuyer { get; init; }
    public int Open { get; init; }
    public decimal RefundValue { get; init; }
    public int UnitsReturned { get; init; }
    public int UnitsDelivered { get; init; }
    public decimal ReturnRatePercent { get; init; }
}

public sealed class ReturnReasonRecord
{
    public string ReasonCode { get; init; } = string.Empty;
    public string? Label { get; set; }
    public int Requests { get; init; }
    public int Exchanges { get; init; }
    public int Units { get; init; }
    public decimal RefundValue { get; init; }
}

public sealed class ReturnCategoryRecord
{
    public int CategoryId { get; init; }
    public string CategoryName { get; init; } = string.Empty;
    public int Requests { get; init; }
    public int Units { get; init; }
    public decimal RefundValue { get; init; }
}

public sealed class ReturnSellerRecord
{
    public long SellerId { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string? SellerName { get; init; }
    public int Requests { get; init; }
    public int Accepted { get; init; }
    public decimal RefundValue { get; init; }
}

public sealed class ReturnsReportResponse
{
    public ReportPeriod Period { get; init; } = new();
    public ReturnsTotalsRecord Totals { get; init; } = new();
    public IReadOnlyList<ReturnReasonRecord> Reasons { get; init; } = [];
    public IReadOnlyList<ReturnCategoryRecord> Categories { get; init; } = [];
    public IReadOnlyList<ReturnSellerRecord> Sellers { get; init; } = [];
}

public sealed record ReturnsReportData(
    ReturnsTotalsRecord Totals,
    IReadOnlyList<ReturnReasonRecord> Reasons,
    IReadOnlyList<ReturnCategoryRecord> Categories,
    IReadOnlyList<ReturnSellerRecord> Sellers);

// ---------------------------------------------------------------- Payments reconciliation

public sealed class ReconciliationTotalsRecord
{
    public int CapturedCount { get; init; }
    public decimal CapturedAmount { get; init; }
    public int OnlineOrders { get; init; }
    public decimal OnlineOrdersAmount { get; init; }
    public decimal GatewayRefunds { get; init; }
    public decimal BankRefunds { get; init; }
    public decimal CodCollected { get; init; }
    public decimal CodRemitted { get; init; }
    public decimal CodOutstanding { get; init; }
    public decimal NetGatewayAmount { get; init; }
}

public sealed class ReconciliationDayRecord
{
    public DateTime Day { get; init; }
    public int CapturedCount { get; init; }
    public decimal CapturedAmount { get; init; }
    public int OnlineOrders { get; init; }
    public decimal OnlineOrdersAmount { get; init; }
    public decimal GatewayRefunds { get; init; }
    public decimal BankRefunds { get; init; }
    public decimal CodCollected { get; init; }
    public decimal CodRemitted { get; init; }
}

public sealed class CapturedPaymentRecord
{
    public long TransactionId { get; init; }
    public string Gateway { get; init; } = string.Empty;
    public string GatewayPaymentId { get; init; } = string.Empty;
    public string? Method { get; init; }
    public decimal Amount { get; init; }
    public DateTime CapturedAt { get; init; }
    public decimal IntentAmount { get; init; }
    public byte IntentStatus { get; init; }
    public string? OrderNumber { get; init; }
    public decimal? OrderTotal { get; init; }
    public string? Issue { get; init; }
}

public sealed class ReconciliationExceptionRecord
{
    public string Type { get; init; } = string.Empty;
    public string? Reference { get; init; }
    public string? OrderNumber { get; init; }
    public decimal Amount { get; init; }
    public DateTime At { get; init; }
    public string Detail { get; init; } = string.Empty;
}

public sealed record ReconciliationData(
    ReconciliationTotalsRecord Totals,
    IReadOnlyList<ReconciliationDayRecord> Days,
    IReadOnlyList<CapturedPaymentRecord> Payments,
    IReadOnlyList<ReconciliationExceptionRecord> Exceptions);

public sealed class ReconciliationResponse
{
    public ReportPeriod Period { get; init; } = new();
    public ReconciliationTotalsRecord Totals { get; init; } = new();

    /// <summary>Captured amount equals the online orders paid and every payment is matched to its order.</summary>
    public bool IsBalanced { get; init; }

    public IReadOnlyList<ReconciliationDayRecord> Days { get; init; } = [];
    public IReadOnlyList<CapturedPaymentRecord> Payments { get; init; } = [];
    public IReadOnlyList<ReconciliationExceptionRecord> Exceptions { get; init; } = [];
}

// ---------------------------------------------------------------- Seller payables / TCS

public sealed class SellerPayablesRecord
{
    public long SellerId { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string? SellerName { get; init; }
    public string? LegalName { get; init; }
    public string? Gstin { get; init; }
    public string? GstStateCode { get; init; }
    public int Orders { get; init; }
    public decimal Sales { get; init; }
    public decimal Refunds { get; init; }
    public decimal NetSales { get; init; }
    public decimal TaxableValue { get; init; }
    public decimal Commission { get; init; }
    public decimal CommissionGst { get; init; }
    public decimal Tcs { get; init; }
    public decimal ShippingCredit { get; init; }
    public decimal NetPayable { get; init; }
}

public sealed class SellerPayablesResponse
{
    public ReportPeriod Period { get; init; } = new();
    public IReadOnlyList<SellerPayablesRecord> Sellers { get; init; } = [];
    public SellerPayablesRecord Totals { get; init; } = new();
}

// ---------------------------------------------------------------- Seller dashboard

public sealed class SellerKpiRecord
{
    public int Orders { get; init; }
    public int Units { get; init; }
    public decimal Sales { get; init; }
    public decimal AverageOrderValue { get; init; }
    public int Cancelled { get; init; }
    public int Rto { get; init; }
    public int Delivered { get; init; }
    public int DeliveredUnits { get; init; }
    public int ReturnedUnits { get; init; }
    public decimal ReturnRatePercent { get; init; }
    public decimal? Rating { get; init; }
}

public sealed class SellerDailyRecord
{
    public DateTime Day { get; init; }
    public int Orders { get; init; }
    public int Units { get; init; }
    public decimal Sales { get; init; }
}

public sealed class SellerWorkQueueRecord
{
    public int ToAccept { get; init; }
    public int ToPack { get; init; }
    public int ToShip { get; init; }
    public int InTransit { get; init; }
    public int OpenReturns { get; init; }
    public int QuestionsToAnswer { get; init; }
}

public sealed record SellerDashboardData(
    SellerKpiRecord Kpis,
    IReadOnlyList<SellerDailyRecord> Daily,
    SellerWorkQueueRecord Queue,
    IReadOnlyList<TopProductRecord> TopProducts);

public sealed class SellerSalesDashboardResponse
{
    public ReportPeriod Period { get; init; } = new();
    public SellerKpiRecord Kpis { get; init; } = new();
    public IReadOnlyList<DailyPoint> Daily { get; init; } = [];
    public SellerWorkQueueRecord Queue { get; init; } = new();
    public IReadOnlyList<TopProductRecord> TopProducts { get; init; } = [];
    public Finance.SellerBalanceResponse Payouts { get; init; } = new();
    public int LowStockCount { get; init; }
    public int OutOfStockCount { get; init; }
}

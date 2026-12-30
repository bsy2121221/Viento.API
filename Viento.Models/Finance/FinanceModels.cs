using Viento.Models.Common;

namespace Viento.Models.Finance;

// ---------------------------------------------------------------- Enums (values match the SQL CHECK constraints)

/// <summary>finance.CommissionRules.Scope.</summary>
public enum CommissionScope : byte
{
    Default = 1,
    Category = 2,
    Seller = 3,
}

/// <summary>finance.SellerLedger.EntryType. Sale and ShippingFee/Adjustment credits are +, the rest are -.</summary>
public enum LedgerEntryType : byte
{
    Sale = 1,
    Refund = 2,
    Commission = 3,
    CommissionGst = 4,
    Tcs = 5,
    ShippingFee = 6,
    Adjustment = 7,
    Payout = 8,

    /// <summary>Courier charge of a VIENTO-booked parcel (100% charged to the seller).</summary>
    ForwardShipping = 9,

    /// <summary>Courier charge for bringing an undelivered parcel back (RTO).</summary>
    RtoShipping = 10,

    /// <summary>The seller's share of a return pickup charge.</summary>
    ReturnShipping = 11,
}

/// <summary>finance.Settlements.Status.</summary>
public enum SettlementStatus : byte
{
    Pending = 1,
    Paid = 2,
    Cancelled = 3,
}

// ---------------------------------------------------------------- Commission rules

/// <summary>finance.usp_CommissionRule_List row.</summary>
public sealed class CommissionRuleRecord
{
    public int Id { get; init; }
    public CommissionScope Scope { get; init; }
    public int? CategoryId { get; init; }
    public string? CategoryName { get; init; }
    public long? SellerId { get; init; }
    public string? SellerName { get; init; }
    public string? SellerCode { get; init; }
    public decimal Percent { get; init; }
    public decimal FixedFee { get; init; }
    public DateTime EffectiveFrom { get; init; }
    public DateTime? EffectiveTo { get; init; }
    public bool IsActive { get; init; }
    public string? Note { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];
}

public sealed record CommissionRuleWrite(
    int? Id,
    CommissionScope Scope,
    int? CategoryId,
    long? SellerId,
    decimal Percent,
    decimal FixedFee,
    DateTime EffectiveFrom,
    DateTime? EffectiveTo,
    bool IsActive,
    string? Note,
    long ByUserId,
    byte[]? RowVer);

public sealed class CommissionRuleResponse
{
    public int Id { get; init; }
    public CommissionScope Scope { get; init; }
    public int? CategoryId { get; init; }
    public string? CategoryName { get; init; }
    public long? SellerId { get; init; }
    public string? SellerName { get; init; }
    public string? SellerCode { get; init; }
    public decimal Percent { get; init; }
    public decimal FixedFee { get; init; }
    public DateTime EffectiveFrom { get; init; }
    public DateTime? EffectiveTo { get; init; }
    public bool IsActive { get; init; }

    /// <summary>Active and in force today.</summary>
    public bool IsCurrent { get; init; }

    public string? Note { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public string RowVersion { get; init; } = string.Empty;
}

/// <summary>
/// Create or update a commission rule. scope: default, category (categoryId) or seller (sellerId, categoryId optional).
/// percent 0-50 of the line value; fixedFee per seller order (seller and default rules only). Dates are UTC;
/// effectiveTo is exclusive (empty = no end).
/// </summary>
public sealed class SaveCommissionRuleRequest
{
    public CommissionScope Scope { get; init; }
    public int? CategoryId { get; init; }
    public long? SellerId { get; init; }
    public decimal Percent { get; init; }
    public decimal FixedFee { get; init; }
    public DateTime? EffectiveFrom { get; init; }
    public DateTime? EffectiveTo { get; init; }
    public bool IsActive { get; init; } = true;
    public string? Note { get; init; }

    /// <summary>Updates only: the rowVersion that was read.</summary>
    public string? RowVersion { get; init; }
}

/// <summary>Explains which rule applies (admin "what commission would this seller pay in this category").</summary>
public sealed class CommissionPreviewResponse
{
    public decimal Percent { get; init; }
    public decimal FixedFee { get; init; }
    public string Source { get; init; } = string.Empty;
    public int? RuleId { get; init; }
}

// ---------------------------------------------------------------- Posting (seller orders ready for the ledger)

/// <summary>ordering.usp_SellerOrder_ListForPosting result 1.</summary>
public sealed class PostingCandidateRecord
{
    public long Id { get; init; }
    public long SellerId { get; init; }
    public long OrderId { get; init; }
    public string OrderNumber { get; init; } = string.Empty;
    public string SubOrderNumber { get; init; } = string.Empty;
    public DateTime PlacedAt { get; init; }
    public byte PaymentMethod { get; init; }
    public DateTime DeliveredAt { get; init; }
    public DateTime ReturnWindowEndAt { get; init; }
    public decimal ItemsTotal { get; init; }
    public decimal DiscountTotal { get; init; }
    public decimal PlatformDiscount { get; init; }
    public decimal SellerDiscount { get; init; }
    public decimal ShippingFee { get; init; }
    public decimal Total { get; init; }
    public bool IsSelfShipped { get; init; }

    /// <summary>Not delivered (RTO): no sale, no commission; only the forward and RTO courier charges are posted.</summary>
    public bool IsRto { get; init; }

    /// <summary>COD fee the buyer paid for this parcel (kept by VIENTO).</summary>
    public decimal CodFeeAmount { get; init; }

    /// <summary>Courier charge VIENTO paid for this parcel (0 when self-shipped).</summary>
    public decimal ForwardShippingCost { get; init; }

    public decimal RtoShippingCost { get; init; }

    /// <summary>Seller share of the pickup charges of refunded returns.</summary>
    public decimal SellerReturnShippingDeduction { get; init; }
}

/// <summary>ordering.usp_SellerOrder_ListForPosting result 2.</summary>
public sealed class PostingLineRecord
{
    public long Id { get; init; }
    public long SellerOrderId { get; init; }
    public long ProductId { get; init; }
    public int? CategoryId { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string? VariantText { get; init; }
    public string Sku { get; init; } = string.Empty;
    public decimal GstRate { get; init; }
    public decimal UnitPrice { get; init; }
    public int Qty { get; init; }
    public decimal Discount { get; init; }
    public decimal TaxAmount { get; init; }
    public decimal LineTotal { get; init; }
    public byte Status { get; init; }
    public int ReturnedQty { get; init; }
}

/// <summary>ordering.usp_SellerOrder_ListForPosting result 3: refunded return quantity per line.</summary>
public sealed class PostingRefundRecord
{
    public long OrderItemId { get; init; }
    public int Qty { get; init; }
    public decimal RefundAmount { get; init; }
}

public sealed record PostingBatch(
    IReadOnlyList<PostingCandidateRecord> SellerOrders,
    IReadOnlyList<PostingLineRecord> Lines,
    IReadOnlyList<PostingRefundRecord> Refunds);

public sealed record LedgerEntryWrite(LedgerEntryType EntryType, decimal Amount, string Description);

/// <summary>The calculated posting of one seller order (finance.usp_Ledger_PostSellerOrder).</summary>
public sealed class SellerOrderPostingWrite
{
    public long SellerOrderId { get; init; }
    public long SellerId { get; init; }
    public long OrderId { get; init; }
    public string OrderNumber { get; init; } = string.Empty;
    public string SubOrderNumber { get; init; } = string.Empty;
    public DateTime PlacedAt { get; init; }
    public DateTime DeliveredAt { get; init; }
    public DateTime ReturnWindowEndAt { get; init; }
    public decimal SaleAmount { get; init; }
    public decimal RefundAmount { get; init; }
    public decimal TaxableValue { get; init; }
    public decimal Commission { get; init; }
    public decimal CommissionGst { get; init; }
    public decimal Tcs { get; init; }
    public decimal ShippingCredit { get; init; }
    public decimal NetAmount { get; init; }
    public decimal CodFeeAmount { get; init; }
    public decimal ForwardShippingDeduction { get; init; }
    public decimal RtoShippingDeduction { get; init; }
    public decimal ReturnShippingDeduction { get; init; }
    public bool IsRto { get; init; }
    public decimal TcsPercent { get; init; }
    public DateTime AvailableOn { get; init; }
    public string? Detail { get; init; }
    public IReadOnlyList<LedgerEntryWrite> Entries { get; init; } = [];
}

/// <summary>One line of the posting calculation (stored as JSON in SellerOrderPostings.Detail).</summary>
public sealed class PostingLineDetail
{
    public long OrderItemId { get; init; }
    public string Product { get; init; } = string.Empty;
    public string Sku { get; init; } = string.Empty;
    public int Qty { get; init; }
    public int RefundedQty { get; init; }
    public decimal SaleValue { get; init; }
    public decimal PlatformDiscount { get; init; }
    public decimal RefundValue { get; init; }
    public decimal NetValue { get; init; }
    public decimal TaxableValue { get; init; }
    public decimal CommissionPercent { get; init; }
    public string CommissionSource { get; init; } = string.Empty;
    public decimal Commission { get; init; }
}

public sealed class PostingResult
{
    public bool Posted { get; init; }
    public long SellerOrderId { get; init; }
}

/// <summary>Outcome of a posting run (job or admin "post now").</summary>
public sealed class PostingRunResponse
{
    public int Checked { get; init; }
    public int Posted { get; init; }
    public int Failed { get; init; }
    public decimal NetPosted { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];
}

/// <summary>finance.usp_Posting_List row.</summary>
public sealed class PostingRecord
{
    public long SellerOrderId { get; init; }
    public long SellerId { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string? SellerName { get; init; }
    public string OrderNumber { get; init; } = string.Empty;
    public string SubOrderNumber { get; init; } = string.Empty;
    public DateTime PlacedAt { get; init; }
    public DateTime DeliveredAt { get; init; }
    public DateTime ReturnWindowEndAt { get; init; }
    public decimal SaleAmount { get; init; }
    public decimal RefundAmount { get; init; }
    public decimal TaxableValue { get; init; }
    public decimal Commission { get; init; }
    public decimal CommissionGst { get; init; }
    public decimal Tcs { get; init; }
    public decimal TcsPercent { get; init; }
    public decimal ShippingCredit { get; init; }
    public decimal NetAmount { get; init; }
    public decimal CodFeeAmount { get; init; }
    public decimal ForwardShippingDeduction { get; init; }
    public decimal RtoShippingDeduction { get; init; }
    public decimal ReturnShippingDeduction { get; init; }
    public bool IsRto { get; init; }
    public string? Detail { get; init; }
    public DateTime PostedAt { get; init; }
}

public sealed class PostingResponse
{
    public long SellerOrderId { get; init; }
    public long SellerId { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string? SellerName { get; init; }
    public string OrderNumber { get; init; } = string.Empty;
    public string SubOrderNumber { get; init; } = string.Empty;
    public DateTime PlacedAt { get; init; }
    public DateTime DeliveredAt { get; init; }
    public DateTime ReturnWindowEndAt { get; init; }
    public decimal SaleAmount { get; init; }
    public decimal RefundAmount { get; init; }
    public decimal TaxableValue { get; init; }
    public decimal Commission { get; init; }
    public decimal CommissionGst { get; init; }
    public decimal Tcs { get; init; }
    public decimal TcsPercent { get; init; }
    public decimal ShippingCredit { get; init; }
    public decimal NetAmount { get; init; }
    public decimal CodFeeAmount { get; init; }
    public decimal ForwardShippingDeduction { get; init; }
    public decimal RtoShippingDeduction { get; init; }
    public decimal ReturnShippingDeduction { get; init; }
    public bool IsRto { get; init; }
    public IReadOnlyList<PostingLineDetail> Lines { get; init; } = [];
    public DateTime PostedAt { get; init; }
}

// ---------------------------------------------------------------- Ledger

/// <summary>finance.usp_Ledger_List / usp_Statement_Get row.</summary>
public sealed class LedgerEntryRecord
{
    public long Id { get; init; }
    public long SellerId { get; init; }
    public string? SellerCode { get; init; }
    public string? SellerName { get; init; }
    public LedgerEntryType EntryType { get; init; }
    public decimal Amount { get; init; }
    public decimal Balance { get; init; }
    public string Description { get; init; } = string.Empty;
    public string RefType { get; init; } = string.Empty;
    public long? RefId { get; init; }
    public long? SellerOrderId { get; init; }
    public string? OrderNumber { get; init; }
    public string? SubOrderNumber { get; init; }
    public DateTime AvailableOn { get; init; }
    public long? SettlementId { get; init; }
    public string? SettlementNumber { get; init; }
    public SettlementStatus? SettlementStatus { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed class LedgerListFilter
{
    public long? SellerId { get; init; }
    public LedgerEntryType? EntryType { get; init; }
    public bool? Settled { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public string? Search { get; init; }
}

/// <summary>
/// Ledger list. entryType: sale, refund, commission, commissionGst, tcs, shippingFee, adjustment, payout.
/// settled: true / false. from / to: dates (yyyy-MM-dd, India time; "to" is inclusive). Newest first (sortDir=asc for oldest).
/// </summary>
public sealed class LedgerListQuery : PagedRequest
{
    public LedgerEntryType? EntryType { get; init; }
    public bool? Settled { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public string? Search { get; init; }

    public LedgerListQuery() => SortDir = "desc";
}

/// <summary>Admin ledger list: the same filters plus sellerId.</summary>
public sealed class AdminLedgerListQuery : PagedRequest
{
    public long? SellerId { get; init; }
    public LedgerEntryType? EntryType { get; init; }
    public bool? Settled { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public string? Search { get; init; }

    public AdminLedgerListQuery() => SortDir = "desc";
}

/// <summary>finance.usp_Ledger_Balance.</summary>
public sealed class SellerBalanceRecord
{
    public long SellerId { get; init; }
    public decimal Available { get; init; }
    public decimal OnHold { get; init; }
    public DateTime? NextReleaseAt { get; init; }
    public decimal InSettlement { get; init; }
    public int PendingSettlementCount { get; init; }
    public decimal PaidTotal { get; init; }
    public decimal? LastPaidAmount { get; init; }
    public DateTime? LastPaidAt { get; init; }
    public string? LastSettlementNumber { get; init; }
    public decimal LifetimeSales { get; init; }
    public decimal LifetimeRefunds { get; init; }
    public decimal LifetimeCommission { get; init; }
    public decimal LifetimeCommissionGst { get; init; }
    public decimal LifetimeTcs { get; init; }
    public int PostedOrders { get; init; }
    public int AwaitingPostingOrders { get; init; }
    public decimal AwaitingPostingValue { get; init; }
}

/// <summary>The seller's payout summary (Payments page).</summary>
public sealed class SellerBalanceResponse
{
    /// <summary>Settled in the next payout run (unsettled and past the hold period).</summary>
    public decimal Available { get; init; }

    /// <summary>Posted but still in the hold period after the return window.</summary>
    public decimal OnHold { get; init; }

    public DateTime? NextReleaseAt { get; init; }

    /// <summary>Generated payouts waiting for the bank transfer.</summary>
    public decimal InSettlement { get; init; }

    public int PendingSettlementCount { get; init; }
    public decimal PaidTotal { get; init; }
    public decimal? LastPaidAmount { get; init; }
    public DateTime? LastPaidAt { get; init; }
    public string? LastSettlementNumber { get; init; }

    /// <summary>Delivered orders whose return window is still open (not in the ledger yet).</summary>
    public int AwaitingPostingOrders { get; init; }

    public decimal AwaitingPostingValue { get; init; }
    public decimal LifetimeSales { get; init; }
    public decimal LifetimeRefunds { get; init; }
    public decimal LifetimeCommission { get; init; }
    public decimal LifetimeCommissionGst { get; init; }
    public decimal LifetimeTcs { get; init; }
    public int PostedOrders { get; init; }
    public string PayoutSchedule { get; init; } = string.Empty;
}

/// <summary>
/// A manual credit (+) or debit (-) on a seller's ledger. Example: { "sellerId": 2, "amount": -150, "reason": "Packaging
/// penalty for VN2612010001-1", "subOrderNumber": "VN2612010001-1" }
/// </summary>
public sealed class CreateAdjustmentRequest
{
    public long SellerId { get; init; }
    public decimal Amount { get; init; }
    public string? Reason { get; init; }
    public string? SubOrderNumber { get; init; }
}

// ---------------------------------------------------------------- Settlements

/// <summary>finance.usp_Settlement_List / Generate / Get row.</summary>
public sealed class SettlementRecord
{
    public long Id { get; init; }
    public string SettlementNumber { get; init; } = string.Empty;
    public long SellerId { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string? SellerName { get; init; }
    public DateTime? PeriodFrom { get; init; }
    public DateTime PeriodTo { get; init; }
    public int EntryCount { get; init; }
    public int OrderCount { get; init; }
    public decimal Gross { get; init; }
    public decimal Deductions { get; init; }
    public decimal NetAmount { get; init; }
    public SettlementStatus Status { get; init; }
    public string? BankHolderName { get; init; }
    public string? BankAccountLast4 { get; init; }
    public string? BankIfsc { get; init; }
    public string? BankName { get; init; }
    public string? UtrNumber { get; init; }
    public DateTime? PaidAt { get; init; }
    public string? Note { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
    public byte[] RowVer { get; init; } = [];
}

/// <summary>finance.usp_Settlement_Get result 3.</summary>
public sealed class SettlementOrderRecord
{
    public long SellerOrderId { get; init; }
    public string OrderNumber { get; init; } = string.Empty;
    public string SubOrderNumber { get; init; } = string.Empty;
    public DateTime PlacedAt { get; init; }
    public DateTime DeliveredAt { get; init; }
    public DateTime ReturnWindowEndAt { get; init; }
    public decimal SaleAmount { get; init; }
    public decimal RefundAmount { get; init; }
    public decimal TaxableValue { get; init; }
    public decimal Commission { get; init; }
    public decimal CommissionGst { get; init; }
    public decimal Tcs { get; init; }
    public decimal ShippingCredit { get; init; }
    public decimal NetAmount { get; init; }
    public decimal CodFeeAmount { get; init; }
    public decimal ForwardShippingDeduction { get; init; }
    public decimal RtoShippingDeduction { get; init; }
    public decimal ReturnShippingDeduction { get; init; }
    public bool IsRto { get; init; }
    public DateTime PostedAt { get; init; }
}

public sealed record SettlementData(
    SettlementRecord Settlement,
    IReadOnlyList<LedgerEntryRecord> Entries,
    IReadOnlyList<SettlementOrderRecord> Orders);

public sealed class SettlementListFilter
{
    public long? SellerId { get; init; }
    public SettlementStatus? Status { get; init; }
    public DateTime? From { get; init; }
    public DateTime? To { get; init; }
    public string? Search { get; init; }
}

/// <summary>Settlements. status: pending, paid, cancelled. from / to: dates (India time, "to" inclusive). sortBy: createdAt, netAmount, paidAt.</summary>
public sealed class SettlementListQuery : PagedRequest
{
    public SettlementStatus? Status { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public string? Search { get; init; }

    public SettlementListQuery() => SortDir = "desc";
}

public sealed class AdminSettlementListQuery : PagedRequest
{
    public long? SellerId { get; init; }
    public SettlementStatus? Status { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public string? Search { get; init; }

    public AdminSettlementListQuery() => SortDir = "desc";
}

public sealed class SettlementListItemResponse
{
    public long Id { get; init; }
    public string SettlementNumber { get; init; } = string.Empty;
    public long SellerId { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string? SellerName { get; init; }
    public DateTime? PeriodFrom { get; init; }
    public DateTime PeriodTo { get; init; }
    public int EntryCount { get; init; }
    public int OrderCount { get; init; }
    public decimal Gross { get; init; }
    public decimal Deductions { get; init; }
    public decimal NetAmount { get; init; }
    public SettlementStatus Status { get; init; }
    public string? BankAccountLast4 { get; init; }
    public string? BankIfsc { get; init; }
    public string? UtrNumber { get; init; }
    public DateTime? PaidAt { get; init; }
    public DateTime CreatedAt { get; init; }
}

/// <summary>A settlement with its breakdown by entry type, the ledger entries and the seller orders it pays.</summary>
public sealed class SettlementResponse
{
    public long Id { get; init; }
    public string SettlementNumber { get; init; } = string.Empty;
    public long SellerId { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string? SellerName { get; init; }
    public DateTime? PeriodFrom { get; init; }
    public DateTime PeriodTo { get; init; }
    public int EntryCount { get; init; }
    public int OrderCount { get; init; }
    public decimal Gross { get; init; }
    public decimal Deductions { get; init; }
    public decimal NetAmount { get; init; }
    public SettlementStatus Status { get; init; }
    public string? BankHolderName { get; init; }
    public string? BankAccountLast4 { get; init; }
    public string? BankIfsc { get; init; }
    public string? BankName { get; init; }
    public string? UtrNumber { get; init; }
    public DateTime? PaidAt { get; init; }
    public string? Note { get; init; }
    public DateTime CreatedAt { get; init; }
    public IReadOnlyList<SettlementBreakdownLine> Breakdown { get; init; } = [];
    public IReadOnlyList<LedgerEntryResponse> Entries { get; init; } = [];
    public IReadOnlyList<SettlementOrderRecord> Orders { get; init; } = [];
    public string RowVersion { get; init; } = string.Empty;
}

public sealed class SettlementBreakdownLine
{
    public LedgerEntryType EntryType { get; init; }
    public string Label { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public int Count { get; init; }
}

public sealed class LedgerEntryResponse
{
    public long Id { get; init; }
    public long SellerId { get; init; }
    public string? SellerCode { get; init; }
    public string? SellerName { get; init; }
    public LedgerEntryType EntryType { get; init; }
    public string EntryLabel { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public decimal? Balance { get; init; }
    public string Description { get; init; } = string.Empty;
    public string? OrderNumber { get; init; }
    public string? SubOrderNumber { get; init; }
    public DateTime AvailableOn { get; init; }
    public string? SettlementNumber { get; init; }
    public SettlementStatus? SettlementStatus { get; init; }
    public DateTime CreatedAt { get; init; }
}

/// <summary>
/// Settlement run. periodTo (optional, UTC): include entries available up to this time (default now). sellerId: one
/// seller only. minAmount: smallest payout (default from Finance:MinPayoutAmount); smaller balances are carried forward.
/// </summary>
public sealed class GenerateSettlementsRequest
{
    public DateTime? PeriodTo { get; init; }
    public long? SellerId { get; init; }
    public decimal? MinAmount { get; init; }
    public string? Note { get; init; }
}

/// <summary>Records the bank transfer. Example: { "utrNumber": "HDFCR52026120712345", "paidAt": "2026-12-07T10:30:00Z", "rowVersion": "..." }</summary>
public sealed class MarkSettlementPaidRequest
{
    public string? UtrNumber { get; init; }
    public DateTime? PaidAt { get; init; }
    public string? Note { get; init; }
    public string? RowVersion { get; init; }
}

public sealed class CancelSettlementRequest
{
    public string? Reason { get; init; }
    public string? RowVersion { get; init; }
}

// ---------------------------------------------------------------- Statement

/// <summary>finance.usp_Statement_Get result 1.</summary>
public sealed class StatementTotalsRecord
{
    public decimal OpeningBalance { get; init; }
    public decimal Sales { get; init; }
    public decimal Refunds { get; init; }
    public decimal Commission { get; init; }
    public decimal CommissionGst { get; init; }
    public decimal Tcs { get; init; }
    public decimal Shipping { get; init; }
    public decimal Adjustments { get; init; }
    public decimal Payouts { get; init; }
    public decimal ClosingBalance { get; init; }
    public int EntryCount { get; init; }
}

/// <summary>finance.usp_Statement_Get result 3.</summary>
public sealed class StatementSellerRecord
{
    public long SellerId { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string? StoreName { get; init; }
    public string? LegalName { get; init; }
    public string? Gstin { get; init; }
    public string? Pan { get; init; }
}

public sealed record StatementData(StatementTotalsRecord Totals, IReadOnlyList<LedgerEntryRecord> Entries, StatementSellerRecord? Seller);

/// <summary>Statement period: from / to are dates (yyyy-MM-dd, India time, both inclusive). Default: the current month.</summary>
public sealed class StatementQuery
{
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }

    /// <summary>json (default), csv or pdf.</summary>
    public string? Format { get; init; }
}

public sealed class StatementResponse
{
    public long SellerId { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string? StoreName { get; init; }
    public string? LegalName { get; init; }
    public string? Gstin { get; init; }
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public StatementTotalsRecord Totals { get; init; } = new();
    public IReadOnlyList<LedgerEntryResponse> Entries { get; init; } = [];
}

// ---------------------------------------------------------------- Admin overview, COD remittances

/// <summary>finance.usp_Finance_Overview result 1.</summary>
public sealed class FinanceOverviewRecord
{
    public decimal AvailableToSettle { get; init; }
    public decimal OnHold { get; init; }
    public decimal PendingPayoutAmount { get; init; }
    public int PendingPayoutCount { get; init; }
    public decimal PaidLast30Days { get; init; }
    public int DeliveredAwaitingPosting { get; init; }
    public decimal CommissionLast30Days { get; init; }
    public decimal TcsLast30Days { get; init; }
}

/// <summary>finance.usp_Finance_Overview result 2.</summary>
public sealed class SellerBalanceRow
{
    public long SellerId { get; init; }
    public string SellerCode { get; init; } = string.Empty;
    public string? SellerName { get; init; }
    public decimal Available { get; init; }
    public decimal OnHold { get; init; }
    public DateTime? NextReleaseAt { get; init; }
}

public sealed class FinanceOverviewResponse
{
    public FinanceOverviewRecord Totals { get; init; } = new();
    public IReadOnlyList<SellerBalanceRow> TopBalances { get; init; } = [];
    public string PayoutSchedule { get; init; } = string.Empty;
    public decimal TcsPercent { get; init; }
    public decimal CommissionGstPercent { get; init; }
    public int SettlementDelayDays { get; init; }
}

/// <summary>payments.usp_CodCollection_List row.</summary>
public sealed class CodCollectionRecord
{
    public long Id { get; init; }
    public long SellerOrderId { get; init; }
    public long OrderId { get; init; }
    public string OrderNumber { get; init; } = string.Empty;
    public string SubOrderNumber { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public DateTime CollectedAt { get; init; }
    public DateTime? RemittedAt { get; init; }
    public string? RemittanceRef { get; init; }
    public string? CourierName { get; init; }
    public string? Awb { get; init; }
}

public sealed class CodTotalsRecord
{
    public decimal Collected { get; init; }
    public decimal Remitted { get; init; }
    public decimal Outstanding { get; init; }
    public int OutstandingCount { get; init; }
}

public sealed class CodCollectionListResponse
{
    public PagedResult<CodCollectionRecord> Page { get; init; } = PagedResult<CodCollectionRecord>.Empty(1, 20);
    public CodTotalsRecord Totals { get; init; } = new();
}

/// <summary>COD collections. remitted: true / false. from / to: dates (India time, "to" inclusive).</summary>
public sealed class CodCollectionListQuery : PagedRequest
{
    public bool? Remitted { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public string? Search { get; init; }

    public CodCollectionListQuery() => SortDir = "desc";
}

/// <summary>Marks COD collections as remitted by the courier. Example: { "ids": [4, 5], "remittanceRef": "SRREM88123", "remittedAt": "2026-12-06" }</summary>
public sealed class MarkCodRemittedRequest
{
    public IReadOnlyList<long> Ids { get; init; } = [];
    public string? RemittanceRef { get; init; }
    public DateTime? RemittedAt { get; init; }
}

public sealed class CodRemittedResponse
{
    public int Updated { get; init; }
    public decimal Amount { get; init; }
}

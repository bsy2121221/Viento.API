using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Audit;
using Viento.Models.Common;
using Viento.Models.Finance;
using Viento.Models.Reporting;
using Viento.Services.Finance;

namespace Viento.API.Controllers.V1.Admin;

/// <summary>
/// Finance: commission rules, the seller ledger, manual adjustments, posting runs, settlements and courier COD remittances.
/// Reading needs finance.view; changing money (rules, adjustments, settlements, payouts, remittances) needs finance.payout
/// (SuperAdmin by default). Sign in again after running Phase7_Deploy.sql so the token carries the permissions.
/// </summary>
[Route(ApiRoutes.V1 + "/admin/finance")]
[Authorize(Policy = Policies.FinanceView)]
public sealed class AdminFinanceController(ICurrentUser currentUser, IFinanceService finance) : ApiControllerBase
{
    /// <summary>What VIENTO owes sellers now: available to settle, on hold, pending payouts, delivered orders not yet posted.</summary>
    [HttpGet("overview")]
    [ProducesResponseType<FinanceOverviewResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Overview(CancellationToken cancellationToken) => Ok(await finance.OverviewAsync(cancellationToken));

    // ---------------------------------------------------------------- Commission rules

    /// <summary>All commission rules (scope: default, category, seller; sellerId; categoryId).</summary>
    [HttpGet("commission-rules")]
    [ProducesResponseType<IReadOnlyList<CommissionRuleResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Rules([FromQuery] CommissionScope? scope, [FromQuery] long? sellerId, [FromQuery] int? categoryId,
        CancellationToken cancellationToken) =>
        Ok(await finance.ListRulesAsync(scope, sellerId, categoryId, cancellationToken));

    /// <summary>
    /// Adds a rule. Examples: { "scope": "category", "categoryId": 4, "percent": 12, "effectiveFrom": "2026-12-01T00:00:00Z" } or
    /// { "scope": "seller", "sellerId": 2, "percent": 8, "fixedFee": 10 }. Rules apply to orders placed from effectiveFrom.
    /// </summary>
    [HttpPost("commission-rules")]
    [Authorize(Policy = Policies.FinancePayout)]
    [ProducesResponseType<CommissionRuleResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateRule([FromBody] SaveCommissionRuleRequest request, CancellationToken cancellationToken) =>
        FromResult(await finance.SaveRuleAsync(currentUser.RequiredUserId, null, request, cancellationToken));

    /// <summary>Changes a rule (send the rowVersion you read). To stop a rule, set effectiveTo rather than deleting it.</summary>
    [HttpPut("commission-rules/{id:int}")]
    [Authorize(Policy = Policies.FinancePayout)]
    [ProducesResponseType<CommissionRuleResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateRule(int id, [FromBody] SaveCommissionRuleRequest request, CancellationToken cancellationToken) =>
        FromResult(await finance.SaveRuleAsync(currentUser.RequiredUserId, id, request, cancellationToken));

    [HttpDelete("commission-rules/{id:int}")]
    [Authorize(Policy = Policies.FinancePayout)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteRule(int id, CancellationToken cancellationToken) =>
        FromResult(await finance.DeleteRuleAsync(currentUser.RequiredUserId, id, cancellationToken));

    /// <summary>Which commission applies to a seller in a category on a date (default: now), and why.</summary>
    [HttpGet("commission-rules/preview")]
    [ProducesResponseType<CommissionPreviewResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Preview([FromQuery] long sellerId, [FromQuery] int? categoryId, [FromQuery] DateTime? at,
        CancellationToken cancellationToken) =>
        Ok(await finance.PreviewCommissionAsync(sellerId, categoryId, at, cancellationToken));

    // ---------------------------------------------------------------- Posting and ledger

    /// <summary>
    /// Posts delivered seller orders whose return window has closed (normally done hourly by the finance job).
    /// sellerOrderId: only that seller order (the window and open-return checks still apply).
    /// </summary>
    [HttpPost("postings/run")]
    [Authorize(Policy = Policies.FinancePayout)]
    [ProducesResponseType<PostingRunResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RunPosting([FromQuery] long? sellerOrderId, CancellationToken cancellationToken) =>
        Ok(await finance.RunPostingAsync(sellerOrderId, cancellationToken));

    /// <summary>Posted seller orders with the per-line calculation (sellerId, from, to, search = order number).</summary>
    [HttpGet("postings")]
    [ProducesResponseType<PagedResult<PostingResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Postings([FromQuery] long? sellerId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to,
        [FromQuery] string? search, [FromQuery] PagedRequest paging, CancellationToken cancellationToken) =>
        Ok(await finance.ListPostingsAsync(sellerId, from, to, search, paging, cancellationToken));

    /// <summary>Ledger entries of every seller (or sellerId) with the seller's running balance.</summary>
    [HttpGet("ledger")]
    [ProducesResponseType<PagedResult<LedgerEntryResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Ledger([FromQuery] AdminLedgerListQuery query, CancellationToken cancellationToken) =>
        Ok(await finance.ListLedgerAsync(query, cancellationToken));

    /// <summary>A manual credit (+) or debit (-) for a seller; it goes into the next settlement.</summary>
    [HttpPost("adjustments")]
    [Authorize(Policy = Policies.FinancePayout)]
    [ProducesResponseType<LedgerEntryResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Adjust([FromBody] CreateAdjustmentRequest request, CancellationToken cancellationToken) =>
        FromResult(await finance.CreateAdjustmentAsync(currentUser.RequiredUserId, request, cancellationToken));

    /// <summary>A seller's statement for a period (JSON, or format=csv / pdf to download).</summary>
    [HttpGet("sellers/{sellerId:long}/statement")]
    [ProducesResponseType<StatementResponse>(StatusCodes.Status200OK)]
    [Produces("application/json", "text/csv", "application/pdf")]
    public async Task<IActionResult> Statement(long sellerId, [FromQuery] StatementQuery query, CancellationToken cancellationToken) =>
        query.Format is "csv" or "pdf"
            ? FromFile(await finance.StatementFileAsync(sellerId, query, cancellationToken))
            : FromResult(await finance.StatementAsync(sellerId, query, cancellationToken));

    // ---------------------------------------------------------------- COD remittances

    /// <summary>Cash collected by couriers (remitted=false: still to be paid to VIENTO), with totals.</summary>
    [HttpGet("cod-collections")]
    [ProducesResponseType<CodCollectionListResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Cod([FromQuery] CodCollectionListQuery query, CancellationToken cancellationToken) =>
        Ok(await finance.ListCodAsync(query, cancellationToken));

    /// <summary>Records the courier's COD remittance for the selected collections.</summary>
    [HttpPost("cod-collections/remitted")]
    [Authorize(Policy = Policies.FinancePayout)]
    [ProducesResponseType<CodRemittedResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> CodRemitted([FromBody] MarkCodRemittedRequest request, CancellationToken cancellationToken) =>
        FromResult(await finance.MarkCodRemittedAsync(currentUser.RequiredUserId, request, cancellationToken));
}

/// <summary>Seller settlements (payouts). Reading needs finance.view; generating, paying and cancelling need finance.payout.</summary>
[Route(ApiRoutes.V1 + "/admin/settlements")]
[Authorize(Policy = Policies.FinanceView)]
public sealed class AdminSettlementsController(ICurrentUser currentUser, IFinanceService finance) : ApiControllerBase
{
    /// <summary>status: pending, paid, cancelled; sellerId; from / to; search (settlement number, UTR, seller).</summary>
    [HttpGet]
    [ProducesResponseType<PagedResult<SettlementListItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] AdminSettlementListQuery query, CancellationToken cancellationToken) =>
        Ok(await finance.ListSettlementsAsync(query, cancellationToken));

    /// <summary>
    /// Settlement run now (the weekly job does the same). Groups every seller's unsettled entries available up to periodTo
    /// into one Pending settlement per seller. Example: {} or { "sellerId": 2 }.
    /// </summary>
    [HttpPost("generate")]
    [Authorize(Policy = Policies.FinancePayout)]
    [ProducesResponseType<IReadOnlyList<SettlementListItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Generate([FromBody] GenerateSettlementsRequest request, CancellationToken cancellationToken) =>
        Ok(await finance.GenerateSettlementsAsync(currentUser.RequiredUserId, request, cancellationToken));

    [HttpGet("{id:long}")]
    [ProducesResponseType<SettlementResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(long id, CancellationToken cancellationToken) =>
        FromResult(await finance.GetSettlementAsync(id, cancellationToken));

    /// <summary>Records the bank transfer (UTR). The seller is told by SMS, email and in-app.</summary>
    [HttpPost("{id:long}/mark-paid")]
    [Authorize(Policy = Policies.FinancePayout)]
    [ProducesResponseType<SettlementResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> MarkPaid(long id, [FromBody] MarkSettlementPaidRequest request, CancellationToken cancellationToken) =>
        FromResult(await finance.MarkPaidAsync(currentUser.RequiredUserId, id, request, cancellationToken));

    /// <summary>Cancels a pending settlement; its entries go into the next run.</summary>
    [HttpPost("{id:long}/cancel")]
    [Authorize(Policy = Policies.FinancePayout)]
    [ProducesResponseType<SettlementResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Cancel(long id, [FromBody] CancelSettlementRequest request, CancellationToken cancellationToken) =>
        FromResult(await finance.CancelSettlementAsync(currentUser.RequiredUserId, id, request, cancellationToken));
}

/// <summary>
/// Dashboards and reports (reports.view). Period: from / to dates in India time (both inclusive, default the last 30 days).
/// Every report can be downloaded with /admin/reports/{report}/csv.
/// </summary>
[Route(ApiRoutes.V1 + "/admin/reports")]
[Authorize(Policy = Policies.ReportsView)]
public sealed class AdminReportsController(IReportService reports) : ApiControllerBase
{
    /// <summary>KPIs (GMV, orders, net sales, AOV, return rate, commission), orders per day, statuses, payment split, top products and sellers, work waiting.</summary>
    [HttpGet("dashboard")]
    [ProducesResponseType<AdminDashboardResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Dashboard([FromQuery] ReportQuery query, CancellationToken cancellationToken) =>
        Ok(await reports.AdminDashboardAsync(query, cancellationToken));

    /// <summary>Sales by day (sellerId optional).</summary>
    [HttpGet("sales")]
    [ProducesResponseType<SalesReportResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Sales([FromQuery] ReportQuery query, CancellationToken cancellationToken) =>
        Ok(await reports.SalesAsync(query, cancellationToken));

    /// <summary>Best-selling products (top, sortBy = revenue or units, sellerId optional).</summary>
    [HttpGet("top-products")]
    [ProducesResponseType<ListReportResponse<TopProductRecord>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> TopProducts([FromQuery] ReportQuery query, CancellationToken cancellationToken) =>
        Ok(await reports.TopProductsAsync(query, cancellationToken));

    [HttpGet("top-sellers")]
    [ProducesResponseType<ListReportResponse<TopSellerRecord>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> TopSellers([FromQuery] ReportQuery query, CancellationToken cancellationToken) =>
        Ok(await reports.TopSellersAsync(query, cancellationToken));

    /// <summary>Returns: rate, reasons, categories and sellers.</summary>
    [HttpGet("returns")]
    [ProducesResponseType<ReturnsReportResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Returns([FromQuery] ReportQuery query, CancellationToken cancellationToken) =>
        Ok(await reports.ReturnsAsync(query, cancellationToken));

    /// <summary>
    /// Payments reconciliation (default: the last 7 days): captured gateway payments vs online orders, refunds, COD collected
    /// and remitted, every captured payment with its order, and the exceptions to look into.
    /// </summary>
    [HttpGet("reconciliation")]
    [ProducesResponseType<ReconciliationResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Reconciliation([FromQuery] ReportQuery query, CancellationToken cancellationToken) =>
        Ok(await reports.ReconciliationAsync(query, cancellationToken));

    /// <summary>Per seller: posted sales, refunds, commission, GST on commission, TCS (GSTR-8 input) and net payable.</summary>
    [HttpGet("seller-payables")]
    [ProducesResponseType<SellerPayablesResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SellerPayables([FromQuery] ReportQuery query, CancellationToken cancellationToken) =>
        Ok(await reports.SellerPayablesAsync(query, cancellationToken));

    /// <summary>CSV download. report: sales, top-products, top-sellers, returns, reconciliation, seller-payables.</summary>
    [HttpGet("{report}/csv")]
    [Produces("text/csv", "application/problem+json")]
    public async Task<IActionResult> Csv(string report, [FromQuery] ReportQuery query, CancellationToken cancellationToken) =>
        FromFile(await reports.CsvAsync(report, query, cancellationToken));
}

/// <summary>The audit log: every admin change (who, what, when, result). SuperAdmin only.</summary>
[Route(ApiRoutes.V1 + "/admin/audit")]
[Authorize(Policy = Policies.SuperAdmin)]
public sealed class AdminAuditController(IAuditService audit) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<AuditEntryRecord>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] AuditListQuery query, CancellationToken cancellationToken) =>
        Ok(await audit.ListAsync(query, cancellationToken));
}

/// <summary>
/// Marketplace commercial settings (finance.MarketplaceConfig): commission %, COD fee per seller parcel, the buyer / seller
/// split of return pickup charges, free delivery for buyers and the RTO charge fallback. Read: finance.view; change:
/// finance.payout. Changes apply to new checkouts and to seller orders posted from then on (cached for 60 s).
/// </summary>
[Route(ApiRoutes.V1 + "/admin/finance/marketplace-config")]
[Authorize(Policy = Policies.FinanceView)]
public sealed class AdminMarketplaceConfigController(ICurrentUser currentUser, IMarketplaceSettingsService settings) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType<MarketplaceSettingsResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) => Ok(await settings.GetResponseAsync(cancellationToken));

    /// <summary>
    /// Example: { "commissionPercent": 10, "codFeeAmount": 35, "customerReturnShippingSharePercent": 50,
    /// "sellerReturnShippingSharePercent": 50, "freeDeliveryForCustomers": true, "rtoChargePercentOfForward": 100, "rowVersion": "..." }
    /// </summary>
    [HttpPut]
    [Authorize(Policy = Policies.FinancePayout)]
    [ProducesResponseType<MarketplaceSettingsResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Save([FromBody] SaveMarketplaceSettingsRequest request, CancellationToken cancellationToken) =>
        FromResult(await settings.SaveAsync(currentUser.RequiredUserId, request, cancellationToken));
}

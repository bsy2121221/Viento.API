using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Common;
using Viento.Models.Finance;
using Viento.Models.Reporting;
using Viento.Services.Finance;

namespace Viento.API.Controllers.V1.Sellers;

/// <summary>
/// The seller's dashboard and payments: sales, orders and returns for a period, payouts (balance, settlements, ledger)
/// and statements (CSV / PDF). Works for suspended sellers too, so they can still see what they are owed.
/// Period: from / to dates in India time (both inclusive, default the last 30 days; statements default to this month).
/// </summary>
[Route(ApiRoutes.V1 + "/seller")]
[Authorize(Policy = Policies.Seller)]
public sealed class SellerFinanceController(ICurrentUser currentUser, IFinanceService finance, IReportService reports) : ApiControllerBase
{
    /// <summary>KPIs, sales per day, work waiting (accept / pack / ship / returns / questions), top products, payouts and stock alerts.</summary>
    [HttpGet("reports/dashboard")]
    [ProducesResponseType<SellerSalesDashboardResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Dashboard([FromQuery] ReportQuery query, CancellationToken cancellationToken) =>
        FromResult(await reports.SellerDashboardAsync(currentUser.RequiredUserId, query, cancellationToken));

    /// <summary>Sales by day (format=csv to download).</summary>
    [HttpGet("reports/sales")]
    [ProducesResponseType<SalesReportResponse>(StatusCodes.Status200OK)]
    [Produces("application/json", "text/csv")]
    public async Task<IActionResult> Sales([FromQuery] ReportQuery query, CancellationToken cancellationToken) =>
        query.Format == "csv"
            ? FromFile(await reports.SellerSalesCsvAsync(currentUser.RequiredUserId, query, cancellationToken))
            : FromResult(await reports.SellerSalesAsync(currentUser.RequiredUserId, query, cancellationToken));

    [HttpGet("reports/top-products")]
    [ProducesResponseType<ListReportResponse<TopProductRecord>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> TopProducts([FromQuery] ReportQuery query, CancellationToken cancellationToken) =>
        FromResult(await reports.SellerTopProductsAsync(currentUser.RequiredUserId, query, cancellationToken));

    /// <summary>Available for the next payout, on hold, in pending settlements, paid so far, and the payout schedule.</summary>
    [HttpGet("payments/summary")]
    [ProducesResponseType<SellerBalanceResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Summary(CancellationToken cancellationToken) =>
        FromResult(await finance.MyBalanceAsync(currentUser.RequiredUserId, cancellationToken));

    /// <summary>Your ledger with the running balance. entryType, settled, from, to, search (order number).</summary>
    [HttpGet("ledger")]
    [ProducesResponseType<PagedResult<LedgerEntryResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Ledger([FromQuery] LedgerListQuery query, CancellationToken cancellationToken) =>
        FromResult(await finance.MyLedgerAsync(currentUser.RequiredUserId, query, cancellationToken));

    /// <summary>Your posted orders with the sale, refund, commission, GST, TCS and net per order.</summary>
    [HttpGet("payments/orders")]
    [ProducesResponseType<PagedResult<PostingResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Postings([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? search,
        [FromQuery] PagedRequest paging, CancellationToken cancellationToken) =>
        FromResult(await finance.MyPostingsAsync(currentUser.RequiredUserId, from, to, search, paging, cancellationToken));

    /// <summary>Your payouts. status: pending, paid, cancelled.</summary>
    [HttpGet("settlements")]
    [ProducesResponseType<PagedResult<SettlementListItemResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Settlements([FromQuery] SettlementListQuery query, CancellationToken cancellationToken) =>
        FromResult(await finance.MySettlementsAsync(currentUser.RequiredUserId, query, cancellationToken));

    [HttpGet("settlements/{settlementNumber}")]
    [ProducesResponseType<SettlementResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Settlement(string settlementNumber, CancellationToken cancellationToken) =>
        FromResult(await finance.MySettlementAsync(currentUser.RequiredUserId, settlementNumber, cancellationToken));

    /// <summary>Account statement (JSON, or format=csv / pdf to download).</summary>
    [HttpGet("statement")]
    [ProducesResponseType<StatementResponse>(StatusCodes.Status200OK)]
    [Produces("application/json", "text/csv", "application/pdf")]
    public async Task<IActionResult> Statement([FromQuery] StatementQuery query, CancellationToken cancellationToken) =>
        query.Format is "csv" or "pdf"
            ? FromFile(await finance.MyStatementFileAsync(currentUser.RequiredUserId, query, cancellationToken))
            : FromResult(await finance.MyStatementAsync(currentUser.RequiredUserId, query, cancellationToken));
}

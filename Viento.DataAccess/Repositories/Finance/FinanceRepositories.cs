using Dapper;
using Viento.DataAccess.Execution;
using Viento.DataAccess.IRepositories.Finance;
using Viento.Models.Audit;
using Viento.Models.Common;
using Viento.Models.Finance;
using Viento.Models.Reporting;

namespace Viento.DataAccess.Repositories.Finance;

internal sealed class FinanceRepository(IStoredProcedureExecutor sp) : IFinanceRepository
{
    public Task<IReadOnlyList<CommissionRuleRecord>> ListRulesAsync(bool activeOnly, CommissionScope? scope, long? sellerId, int? categoryId,
        CancellationToken cancellationToken = default) =>
        sp.QueryAsync<CommissionRuleRecord>("[finance].[usp_CommissionRule_List]", new
        {
            ActiveOnly = activeOnly,
            Scope = (byte?)scope,
            SellerId = sellerId,
            CategoryId = categoryId,
        }, cancellationToken);

    public async Task<int> SaveRuleAsync(CommissionRuleWrite v, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<int>("[finance].[usp_CommissionRule_Save]", new
        {
            v.Id,
            Scope = (byte)v.Scope,
            v.CategoryId,
            v.SellerId,
            v.Percent,
            v.FixedFee,
            v.EffectiveFrom,
            v.EffectiveTo,
            v.IsActive,
            v.Note,
            v.ByUserId,
            v.RowVer,
        }, cancellationToken);

    public Task DeleteRuleAsync(int id, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[finance].[usp_CommissionRule_Delete]", new { Id = id }, cancellationToken);

    public async Task<PostingResult> PostSellerOrderAsync(SellerOrderPostingWrite v, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<PostingResult>("[finance].[usp_Ledger_PostSellerOrder]", new
        {
            v.SellerOrderId,
            v.SellerId,
            v.OrderId,
            v.OrderNumber,
            v.SubOrderNumber,
            v.PlacedAt,
            v.DeliveredAt,
            v.ReturnWindowEndAt,
            v.SaleAmount,
            v.RefundAmount,
            v.TaxableValue,
            v.Commission,
            v.CommissionGst,
            v.Tcs,
            v.ShippingCredit,
            v.NetAmount,
            v.TcsPercent,
            v.AvailableOn,
            v.Detail,
            v.CodFeeAmount,
            v.ForwardShippingDeduction,
            v.RtoShippingDeduction,
            v.ReturnShippingDeduction,
            v.IsRto,
            Entries = Tvp.Create("[finance].[LedgerEntryTvp]", t =>
            {
                t.Columns.Add("EntryType", typeof(byte));
                t.Columns.Add("Amount", typeof(decimal));
                t.Columns.Add("Description", typeof(string));
            }, v.Entries.Select(e => new object?[] { (byte)e.EntryType, e.Amount, e.Description })),
        }, cancellationToken))!;

    public Task<PagedResult<PostingRecord>> ListPostingsAsync(long? sellerId, DateTime? from, DateTime? to, string? search, PagedRequest paging,
        CancellationToken cancellationToken = default) =>
        sp.QueryPagedAsync<PostingRecord>("[finance].[usp_Posting_List]", new
        {
            SellerId = sellerId,
            From = from,
            To = to,
            Search = search,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, paging, cancellationToken);

    public Task<PagedResult<LedgerEntryRecord>> ListLedgerAsync(LedgerListFilter f, PagedRequest paging, CancellationToken cancellationToken = default) =>
        sp.QueryPagedAsync<LedgerEntryRecord>("[finance].[usp_Ledger_List]", new
        {
            f.SellerId,
            EntryType = (byte?)f.EntryType,
            f.Settled,
            f.From,
            f.To,
            f.Search,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, paging, cancellationToken);

    public async Task<SellerBalanceRecord> GetBalanceAsync(long sellerId, DateTime now, CancellationToken cancellationToken = default) =>
        await sp.QuerySingleOrDefaultAsync<SellerBalanceRecord>("[finance].[usp_Ledger_Balance]", new { SellerId = sellerId, Now = now }, cancellationToken)
        ?? new SellerBalanceRecord { SellerId = sellerId };

    public async Task<long> CreateAdjustmentAsync(long sellerId, decimal amount, string description, string? subOrderNumber, long byUserId,
        CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<long>("[finance].[usp_Adjustment_Create]", new
        {
            SellerId = sellerId,
            Amount = amount,
            Description = description,
            SubOrderNumber = subOrderNumber,
            ByUserId = byUserId,
        }, cancellationToken);

    public Task<IReadOnlyList<SettlementRecord>> GenerateSettlementsAsync(DateTime periodTo, long? sellerId, decimal minAmount, bool includeOfficialStore,
        string? note, long? byUserId, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<SettlementRecord>("[finance].[usp_Settlement_Generate]", new
        {
            PeriodTo = periodTo,
            SellerId = sellerId,
            MinAmount = minAmount,
            IncludeOfficialStore = includeOfficialStore,
            Note = note,
            ByUserId = byUserId,
        }, cancellationToken);

    public Task<PagedResult<SettlementRecord>> ListSettlementsAsync(SettlementListFilter f, PagedRequest paging, CancellationToken cancellationToken = default) =>
        sp.QueryPagedAsync<SettlementRecord>("[finance].[usp_Settlement_List]", new
        {
            f.SellerId,
            Status = (byte?)f.Status,
            f.From,
            f.To,
            f.Search,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, paging, cancellationToken);

    public Task<SettlementData?> GetSettlementAsync(long? id, string? settlementNumber, long? sellerId, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[finance].[usp_Settlement_Get]", new { Id = id, SettlementNumber = settlementNumber, SellerId = sellerId },
            ReadSettlement, cancellationToken);

    public Task<SettlementData?> MarkPaidAsync(long id, string utrNumber, DateTime paidAt, string? note, long byUserId, byte[]? rowVer,
        CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[finance].[usp_Settlement_MarkPaid]", new
        {
            Id = id,
            UtrNumber = utrNumber,
            PaidAt = paidAt,
            Note = note,
            ByUserId = byUserId,
            RowVer = rowVer,
        }, ReadSettlement, cancellationToken);

    public Task<SettlementData?> CancelSettlementAsync(long id, string reason, long byUserId, byte[]? rowVer, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[finance].[usp_Settlement_Cancel]", new { Id = id, Reason = reason, ByUserId = byUserId, RowVer = rowVer },
            ReadSettlement, cancellationToken);

    public Task<StatementData> GetStatementAsync(long sellerId, DateTime from, DateTime to, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[finance].[usp_Statement_Get]", new { SellerId = sellerId, From = from, To = to }, async grid =>
        {
            var totals = await grid.ReadSingleOrDefaultAsync<StatementTotalsRecord>() ?? new StatementTotalsRecord();
            var entries = (await grid.ReadAsync<LedgerEntryRecord>()).AsList();
            var seller = await grid.ReadSingleOrDefaultAsync<StatementSellerRecord>();
            return new StatementData(totals, entries, seller);
        }, cancellationToken);

    public Task<(FinanceOverviewRecord Totals, IReadOnlyList<SellerBalanceRow> TopBalances)> GetOverviewAsync(DateTime now, int top,
        CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[finance].[usp_Finance_Overview]", new { Now = now, Top = top }, async grid =>
        {
            var totals = await grid.ReadSingleOrDefaultAsync<FinanceOverviewRecord>() ?? new FinanceOverviewRecord();
            IReadOnlyList<SellerBalanceRow> rows = (await grid.ReadAsync<SellerBalanceRow>()).AsList();
            return (totals, rows);
        }, cancellationToken);

    private static async Task<SettlementData?> ReadSettlement(SqlMapper.GridReader grid)
    {
        var settlement = await grid.ReadSingleOrDefaultAsync<SettlementRecord>();
        var entries = (await grid.ReadAsync<LedgerEntryRecord>()).AsList();
        var orders = (await grid.ReadAsync<SettlementOrderRecord>()).AsList();
        return settlement is null ? null : new SettlementData(settlement, entries, orders);
    }
}

internal sealed class FinanceOrderSource(IStoredProcedureExecutor sp) : IFinanceOrderSource
{
    public Task<PostingBatch> ListForPostingAsync(DateTime now, int graceHours, int top, long? sellerOrderId, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[ordering].[usp_SellerOrder_ListForPosting]", new
        {
            Now = now,
            GraceHours = graceHours,
            Top = top,
            SellerOrderId = sellerOrderId,
        }, async grid =>
        {
            var orders = (await grid.ReadAsync<PostingCandidateRecord>()).AsList();
            var lines = (await grid.ReadAsync<PostingLineRecord>()).AsList();
            var refunds = (await grid.ReadAsync<PostingRefundRecord>()).AsList();
            return new PostingBatch(orders, lines, refunds);
        }, cancellationToken);

    public Task SetFinanceAsync(long sellerOrderId, decimal commission, decimal tcs, decimal netPayable, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[ordering].[usp_SellerOrder_SetFinance]", new
        {
            SellerOrderId = sellerOrderId,
            Commission = commission,
            Tcs = tcs,
            NetPayable = netPayable,
        }, cancellationToken);
}

internal sealed class CodCollectionRepository(IStoredProcedureExecutor sp) : ICodCollectionRepository
{
    public Task<(PagedResult<CodCollectionRecord> Page, CodTotalsRecord Totals)> ListAsync(bool? remitted, DateTime? from, DateTime? to, string? search,
        PagedRequest paging, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[payments].[usp_CodCollection_List]", new
        {
            Remitted = remitted,
            From = from,
            To = to,
            Search = search,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, async grid =>
        {
            var rows = (await grid.ReadAsync<CodCollectionRecord>()).AsList();
            var total = await grid.ReadSingleOrDefaultAsync<int>();
            var totals = await grid.ReadSingleOrDefaultAsync<CodTotalsRecord>() ?? new CodTotalsRecord();
            return (new PagedResult<CodCollectionRecord>(rows, total, paging.PageNumber, paging.PageSize), totals);
        }, cancellationToken);

    public async Task<CodRemittedResponse> MarkRemittedAsync(IReadOnlyList<long> ids, string remittanceRef, DateTime remittedAt,
        CancellationToken cancellationToken = default) =>
        await sp.QuerySingleOrDefaultAsync<CodRemittedResponse>("[payments].[usp_CodCollection_MarkRemitted]", new
        {
            Ids = Tvp.IdList(ids),
            RemittanceRef = remittanceRef,
            RemittedAt = remittedAt,
        }, cancellationToken) ?? new CodRemittedResponse();
}

internal sealed class ReportingRepository(IStoredProcedureExecutor sp) : IReportingRepository
{
    public Task<AdminDashboardData> AdminDashboardAsync(DateTime from, DateTime to, int utcOffsetMinutes, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[reporting].[usp_Admin_Dashboard]", new { From = from, To = to, UtcOffsetMinutes = utcOffsetMinutes }, async grid =>
        {
            var kpis = await grid.ReadSingleOrDefaultAsync<AdminKpiRecord>() ?? new AdminKpiRecord();
            var daily = (await grid.ReadAsync<DailyOrdersRecord>()).AsList();
            var statuses = (await grid.ReadAsync<StatusCountRecord>()).AsList();
            var methods = (await grid.ReadAsync<PaymentMethodSplitRecord>()).AsList();
            var products = (await grid.ReadAsync<TopProductRecord>()).AsList();
            var sellers = (await grid.ReadAsync<TopSellerRecord>()).AsList();
            var queue = await grid.ReadSingleOrDefaultAsync<AdminWorkQueueRecord>() ?? new AdminWorkQueueRecord();
            return new AdminDashboardData(kpis, daily, statuses, methods, products, sellers, queue);
        }, cancellationToken);

    public Task<IReadOnlyList<SalesDayRecord>> SalesDailyAsync(DateTime from, DateTime to, long? sellerId, int utcOffsetMinutes,
        CancellationToken cancellationToken = default) =>
        sp.QueryAsync<SalesDayRecord>("[reporting].[usp_Sales_Daily]", new
        {
            From = from,
            To = to,
            SellerId = sellerId,
            UtcOffsetMinutes = utcOffsetMinutes,
        }, cancellationToken);

    public Task<IReadOnlyList<TopProductRecord>> TopProductsAsync(DateTime from, DateTime to, long? sellerId, int top, string? sortBy,
        CancellationToken cancellationToken = default) =>
        sp.QueryAsync<TopProductRecord>("[reporting].[usp_TopProducts]", new
        {
            From = from,
            To = to,
            SellerId = sellerId,
            Top = top,
            SortBy = sortBy,
        }, cancellationToken);

    public Task<IReadOnlyList<TopSellerRecord>> TopSellersAsync(DateTime from, DateTime to, int top, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<TopSellerRecord>("[reporting].[usp_TopSellers]", new { From = from, To = to, Top = top }, cancellationToken);

    public Task<ReturnsReportData> ReturnsAsync(DateTime from, DateTime to, long? sellerId, CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[reporting].[usp_Returns_Report]", new { From = from, To = to, SellerId = sellerId }, async grid =>
        {
            var totals = await grid.ReadSingleOrDefaultAsync<ReturnsTotalsRecord>() ?? new ReturnsTotalsRecord();
            var reasons = (await grid.ReadAsync<ReturnReasonRecord>()).AsList();
            var categories = (await grid.ReadAsync<ReturnCategoryRecord>()).AsList();
            var sellers = (await grid.ReadAsync<ReturnSellerRecord>()).AsList();
            return new ReturnsReportData(totals, reasons, categories, sellers);
        }, cancellationToken);

    public Task<ReconciliationData> ReconciliationAsync(DateTime from, DateTime to, int utcOffsetMinutes, int codRemitDays,
        CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[reporting].[usp_Payments_Reconciliation]", new
        {
            From = from,
            To = to,
            UtcOffsetMinutes = utcOffsetMinutes,
            CodRemitDays = codRemitDays,
        }, async grid =>
        {
            var totals = await grid.ReadSingleOrDefaultAsync<ReconciliationTotalsRecord>() ?? new ReconciliationTotalsRecord();
            var days = (await grid.ReadAsync<ReconciliationDayRecord>()).AsList();
            var payments = (await grid.ReadAsync<CapturedPaymentRecord>()).AsList();
            var exceptions = (await grid.ReadAsync<ReconciliationExceptionRecord>()).AsList();
            return new ReconciliationData(totals, days, payments, exceptions);
        }, cancellationToken);

    public Task<(IReadOnlyList<SellerPayablesRecord> Sellers, SellerPayablesRecord Totals)> SellerPayablesAsync(DateTime from, DateTime to, long? sellerId,
        CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[reporting].[usp_SellerPayables_Report]", new { From = from, To = to, SellerId = sellerId }, async grid =>
        {
            IReadOnlyList<SellerPayablesRecord> rows = (await grid.ReadAsync<SellerPayablesRecord>()).AsList();
            var totals = await grid.ReadSingleOrDefaultAsync<SellerPayablesRecord>() ?? new SellerPayablesRecord();
            return (rows, totals);
        }, cancellationToken);

    public Task<SellerDashboardData> SellerDashboardAsync(long sellerId, DateTime from, DateTime to, int utcOffsetMinutes,
        CancellationToken cancellationToken = default) =>
        sp.QueryMultipleAsync("[reporting].[usp_Seller_Dashboard]", new
        {
            SellerId = sellerId,
            From = from,
            To = to,
            UtcOffsetMinutes = utcOffsetMinutes,
        }, async grid =>
        {
            var kpis = await grid.ReadSingleOrDefaultAsync<SellerKpiRecord>() ?? new SellerKpiRecord();
            var daily = (await grid.ReadAsync<SellerDailyRecord>()).AsList();
            var queue = await grid.ReadSingleOrDefaultAsync<SellerWorkQueueRecord>() ?? new SellerWorkQueueRecord();
            var products = (await grid.ReadAsync<TopProductRecord>()).AsList();
            return new SellerDashboardData(kpis, daily, queue, products);
        }, cancellationToken);
}

internal sealed class AuditRepository(IStoredProcedureExecutor sp) : IAuditRepository
{
    public Task WriteAsync(AuditWrite e, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[audit].[usp_Audit_Write]", new
        {
            e.UserId,
            e.UserName,
            e.Action,
            e.EntityType,
            e.EntityId,
            e.OldValues,
            e.NewValues,
            StatusCode = (short?)e.StatusCode,
            e.CorrelationId,
            e.IpHash,
        }, cancellationToken);

    public Task<PagedResult<AuditEntryRecord>> ListAsync(AuditListFilter f, PagedRequest paging, CancellationToken cancellationToken = default) =>
        sp.QueryPagedAsync<AuditEntryRecord>("[audit].[usp_Audit_List]", new
        {
            f.UserId,
            f.EntityType,
            f.EntityId,
            f.Action,
            f.From,
            f.To,
            f.FailedOnly,
            f.Search,
            paging.PageNumber,
            paging.PageSize,
            paging.SortBy,
            paging.SortDir,
        }, paging, cancellationToken);
}

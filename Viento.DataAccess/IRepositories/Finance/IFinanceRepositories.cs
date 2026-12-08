using Viento.Models.Audit;
using Viento.Models.Common;
using Viento.Models.Finance;
using Viento.Models.Reporting;

namespace Viento.DataAccess.IRepositories.Finance;

/// <summary>finance schema: commission rules, seller ledger, postings, settlements and statements.</summary>
public interface IFinanceRepository
{
    Task<IReadOnlyList<CommissionRuleRecord>> ListRulesAsync(bool activeOnly, CommissionScope? scope, long? sellerId, int? categoryId,
        CancellationToken cancellationToken = default);

    Task<int> SaveRuleAsync(CommissionRuleWrite values, CancellationToken cancellationToken = default);
    Task DeleteRuleAsync(int id, CancellationToken cancellationToken = default);

    Task<PostingResult> PostSellerOrderAsync(SellerOrderPostingWrite values, CancellationToken cancellationToken = default);
    Task<PagedResult<PostingRecord>> ListPostingsAsync(long? sellerId, DateTime? from, DateTime? to, string? search, PagedRequest paging,
        CancellationToken cancellationToken = default);

    Task<PagedResult<LedgerEntryRecord>> ListLedgerAsync(LedgerListFilter filter, PagedRequest paging, CancellationToken cancellationToken = default);
    Task<SellerBalanceRecord> GetBalanceAsync(long sellerId, DateTime now, CancellationToken cancellationToken = default);
    Task<long> CreateAdjustmentAsync(long sellerId, decimal amount, string description, string? subOrderNumber, long byUserId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SettlementRecord>> GenerateSettlementsAsync(DateTime periodTo, long? sellerId, decimal minAmount, bool includeOfficialStore,
        string? note, long? byUserId, CancellationToken cancellationToken = default);

    Task<PagedResult<SettlementRecord>> ListSettlementsAsync(SettlementListFilter filter, PagedRequest paging, CancellationToken cancellationToken = default);
    Task<SettlementData?> GetSettlementAsync(long? id, string? settlementNumber, long? sellerId, CancellationToken cancellationToken = default);
    Task<SettlementData?> MarkPaidAsync(long id, string utrNumber, DateTime paidAt, string? note, long byUserId, byte[]? rowVer,
        CancellationToken cancellationToken = default);
    Task<SettlementData?> CancelSettlementAsync(long id, string reason, long byUserId, byte[]? rowVer, CancellationToken cancellationToken = default);

    Task<StatementData> GetStatementAsync(long sellerId, DateTime from, DateTime to, CancellationToken cancellationToken = default);
    Task<(FinanceOverviewRecord Totals, IReadOnlyList<SellerBalanceRow> TopBalances)> GetOverviewAsync(DateTime now, int top,
        CancellationToken cancellationToken = default);
}

/// <summary>ordering procedures used by finance: seller orders ready for posting, and storing the posted result.</summary>
public interface IFinanceOrderSource
{
    Task<PostingBatch> ListForPostingAsync(DateTime now, int graceHours, int top, long? sellerOrderId, CancellationToken cancellationToken = default);
    Task SetFinanceAsync(long sellerOrderId, decimal commission, decimal tcs, decimal netPayable, CancellationToken cancellationToken = default);
}

/// <summary>payments.CodCollections: cash collected by couriers and its remittance to VIENTO.</summary>
public interface ICodCollectionRepository
{
    Task<(PagedResult<CodCollectionRecord> Page, CodTotalsRecord Totals)> ListAsync(bool? remitted, DateTime? from, DateTime? to, string? search,
        PagedRequest paging, CancellationToken cancellationToken = default);

    Task<CodRemittedResponse> MarkRemittedAsync(IReadOnlyList<long> ids, string remittanceRef, DateTime remittedAt,
        CancellationToken cancellationToken = default);
}

/// <summary>reporting schema (read only, across modules).</summary>
public interface IReportingRepository
{
    Task<AdminDashboardData> AdminDashboardAsync(DateTime from, DateTime to, int utcOffsetMinutes, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SalesDayRecord>> SalesDailyAsync(DateTime from, DateTime to, long? sellerId, int utcOffsetMinutes, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TopProductRecord>> TopProductsAsync(DateTime from, DateTime to, long? sellerId, int top, string? sortBy, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TopSellerRecord>> TopSellersAsync(DateTime from, DateTime to, int top, CancellationToken cancellationToken = default);
    Task<ReturnsReportData> ReturnsAsync(DateTime from, DateTime to, long? sellerId, CancellationToken cancellationToken = default);
    Task<ReconciliationData> ReconciliationAsync(DateTime from, DateTime to, int utcOffsetMinutes, int codRemitDays, CancellationToken cancellationToken = default);
    Task<(IReadOnlyList<SellerPayablesRecord> Sellers, SellerPayablesRecord Totals)> SellerPayablesAsync(DateTime from, DateTime to, long? sellerId,
        CancellationToken cancellationToken = default);
    Task<SellerDashboardData> SellerDashboardAsync(long sellerId, DateTime from, DateTime to, int utcOffsetMinutes, CancellationToken cancellationToken = default);
}

/// <summary>audit schema: the admin audit log.</summary>
public interface IAuditRepository
{
    Task WriteAsync(AuditWrite entry, CancellationToken cancellationToken = default);
    Task<PagedResult<AuditEntryRecord>> ListAsync(AuditListFilter filter, PagedRequest paging, CancellationToken cancellationToken = default);
}

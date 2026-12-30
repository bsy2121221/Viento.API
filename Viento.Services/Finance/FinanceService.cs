using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.DataAccess.IRepositories.Finance;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Audit;
using Viento.Models.Common;
using Viento.Models.Finance;
using Viento.Models.Sellers;
using Viento.Services.Catalog;
using Viento.Services.Commerce;
using Viento.Services.Notifications;
using Viento.Services.People;

namespace Viento.Services.Finance;

/// <summary>
/// Seller money: commission rules, posting delivered orders to the seller ledger once the return window has closed,
/// manual adjustments, settlement runs, payouts (UTR), statements and the courier COD remittances.
/// </summary>
public interface IFinanceService
{
    // Commission rules (finance.view to read, finance.payout to change)
    Task<IReadOnlyList<CommissionRuleResponse>> ListRulesAsync(CommissionScope? scope, long? sellerId, int? categoryId, CancellationToken cancellationToken = default);
    Task<Result<CommissionRuleResponse>> SaveRuleAsync(long adminUserId, int? id, SaveCommissionRuleRequest request, CancellationToken cancellationToken = default);
    Task<Result> DeleteRuleAsync(long adminUserId, int id, CancellationToken cancellationToken = default);
    Task<CommissionPreviewResponse> PreviewCommissionAsync(long sellerId, int? categoryId, DateTime? at, CancellationToken cancellationToken = default);

    // Posting
    Task<PostingRunResponse> RunPostingAsync(long? sellerOrderId, CancellationToken cancellationToken = default);
    Task<PagedResult<PostingResponse>> ListPostingsAsync(long? sellerId, DateOnly? from, DateOnly? to, string? search, PagedRequest paging,
        CancellationToken cancellationToken = default);

    // Ledger and adjustments
    Task<PagedResult<LedgerEntryResponse>> ListLedgerAsync(AdminLedgerListQuery query, CancellationToken cancellationToken = default);
    Task<Result<LedgerEntryResponse>> CreateAdjustmentAsync(long adminUserId, CreateAdjustmentRequest request, CancellationToken cancellationToken = default);

    // Settlements
    Task<IReadOnlyList<SettlementListItemResponse>> GenerateSettlementsAsync(long? adminUserId, GenerateSettlementsRequest request,
        CancellationToken cancellationToken = default);
    Task<PagedResult<SettlementListItemResponse>> ListSettlementsAsync(AdminSettlementListQuery query, CancellationToken cancellationToken = default);
    Task<Result<SettlementResponse>> GetSettlementAsync(long id, CancellationToken cancellationToken = default);
    Task<Result<SettlementResponse>> MarkPaidAsync(long adminUserId, long id, MarkSettlementPaidRequest request, CancellationToken cancellationToken = default);
    Task<Result<SettlementResponse>> CancelSettlementAsync(long adminUserId, long id, CancelSettlementRequest request, CancellationToken cancellationToken = default);
    Task<FinanceOverviewResponse> OverviewAsync(CancellationToken cancellationToken = default);

    // Statements (admin for any seller; the seller for themselves)
    Task<Result<StatementResponse>> StatementAsync(long sellerId, StatementQuery query, CancellationToken cancellationToken = default);
    Task<Result<FileDownload>> StatementFileAsync(long sellerId, StatementQuery query, CancellationToken cancellationToken = default);

    // Seller panel (resolved from the signed-in seller user)
    Task<Result<SellerBalanceResponse>> MyBalanceAsync(long userId, CancellationToken cancellationToken = default);
    Task<Result<PagedResult<LedgerEntryResponse>>> MyLedgerAsync(long userId, LedgerListQuery query, CancellationToken cancellationToken = default);
    Task<Result<PagedResult<SettlementListItemResponse>>> MySettlementsAsync(long userId, SettlementListQuery query, CancellationToken cancellationToken = default);
    Task<Result<SettlementResponse>> MySettlementAsync(long userId, string settlementNumber, CancellationToken cancellationToken = default);
    Task<Result<PagedResult<PostingResponse>>> MyPostingsAsync(long userId, DateOnly? from, DateOnly? to, string? search, PagedRequest paging,
        CancellationToken cancellationToken = default);
    Task<Result<StatementResponse>> MyStatementAsync(long userId, StatementQuery query, CancellationToken cancellationToken = default);
    Task<Result<FileDownload>> MyStatementFileAsync(long userId, StatementQuery query, CancellationToken cancellationToken = default);
    Task<Result<long>> SellerIdAsync(long userId, CancellationToken cancellationToken = default);

    // Courier COD remittances
    Task<CodCollectionListResponse> ListCodAsync(CodCollectionListQuery query, CancellationToken cancellationToken = default);
    Task<Result<CodRemittedResponse>> MarkCodRemittedAsync(long adminUserId, MarkCodRemittedRequest request, CancellationToken cancellationToken = default);

    /// <summary>Background job: weekly settlement run when due (idempotent: entries are never settled twice).</summary>
    Task<int> RunScheduledSettlementAsync(CancellationToken cancellationToken = default);
}

internal sealed class FinanceService(
    IFinanceRepository finance,
    IFinanceOrderSource orders,
    ICodCollectionRepository cod,
    ICategoryCache categories,
    ISellerRepository sellers,
    IPublicSellerRepository publicSellers,
    IAuditRepository audit,
    IOutboxRepository outbox,
    IMarketplaceSettingsService marketplace,
    IUnitOfWork unitOfWork,
    IClock clock,
    IOptions<FinanceOptions> options,
    ILogger<FinanceService> logger) : IFinanceService
{
    private readonly FinanceOptions _o = options.Value;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly Error SettlementNotFound = Error.NotFound("Finance.SettlementNotFound", "Settlement not found.");
    private static readonly Error NotASeller = Error.Forbidden("Finance.NotASeller", "Sign in with your seller account.");

    // ---------------------------------------------------------------- Commission rules

    public async Task<IReadOnlyList<CommissionRuleResponse>> ListRulesAsync(CommissionScope? scope, long? sellerId, int? categoryId,
        CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var rows = await finance.ListRulesAsync(false, scope, sellerId, categoryId, cancellationToken);
        return rows.Select(r => ToResponse(r, now)).ToList();
    }

    public async Task<Result<CommissionRuleResponse>> SaveRuleAsync(long adminUserId, int? id, SaveCommissionRuleRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(request.Scope)) return Error.Validation("Finance.InvalidScope", "Choose default, category or seller.");
        if (request.Percent is < 0 or > 50) return Error.Validation("Finance.InvalidCommission", "Commission must be between 0% and 50%.");
        if (request.FixedFee is < 0 or > 10000) return Error.Validation("Finance.InvalidFixedFee", "The fixed fee must be between 0 and 10,000.");
        if (request.Scope == CommissionScope.Category && request.FixedFee > 0)
            return Error.Validation("Finance.FixedFeeScope", "A fixed fee can be set on the default rule or a seller rule only.");
        if (request.Scope == CommissionScope.Seller && request.CategoryId is not null && request.FixedFee > 0)
            return Error.Validation("Finance.FixedFeeScope", "A seller + category rule cannot have a fixed fee; set it on the seller rule.");

        var from = request.EffectiveFrom is DateTime f ? Utc(f) : clock.UtcNow;
        var to = request.EffectiveTo is DateTime t ? Utc(t) : (DateTime?)null;
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > 300) return Error.Validation("Finance.NoteTooLong", "Keep the note under 300 characters.");

        var write = new CommissionRuleWrite(id, request.Scope,
            request.Scope == CommissionScope.Default ? null : request.CategoryId,
            request.Scope == CommissionScope.Seller ? request.SellerId : null,
            PostingCalculator.Round(request.Percent), PostingCalculator.Round(request.FixedFee), from, to, request.IsActive, note,
            adminUserId, RowVersion.Decode(request.RowVersion));
        var savedId = await finance.SaveRuleAsync(write, cancellationToken);

        await audit.WriteAsync(new AuditWrite(adminUserId, null, id is null ? "finance.commission-rule.created" : "finance.commission-rule.updated",
            "commission-rules", savedId.ToString(CultureInfo.InvariantCulture), null,
            JsonSerializer.Serialize(new { write.Scope, write.CategoryId, write.SellerId, write.Percent, write.FixedFee, from, to, write.IsActive }, Json)),
            cancellationToken);

        var rule = (await finance.ListRulesAsync(false, null, null, null, cancellationToken)).FirstOrDefault(r => r.Id == savedId);
        return rule is null ? Error.NotFound("Finance.RuleNotFound", "Commission rule not found.") : ToResponse(rule, clock.UtcNow);
    }

    public async Task<Result> DeleteRuleAsync(long adminUserId, int id, CancellationToken cancellationToken = default)
    {
        await finance.DeleteRuleAsync(id, cancellationToken);
        await audit.WriteAsync(new AuditWrite(adminUserId, null, "finance.commission-rule.deleted", "commission-rules",
            id.ToString(CultureInfo.InvariantCulture)), cancellationToken);
        return Result.Success();
    }

    public async Task<CommissionPreviewResponse> PreviewCommissionAsync(long sellerId, int? categoryId, DateTime? at, CancellationToken cancellationToken = default)
    {
        var resolver = await ResolverAsync(cancellationToken);
        var when = at is DateTime a ? Utc(a) : clock.UtcNow;
        var choice = resolver.ForLine(sellerId, categoryId, when);
        return new CommissionPreviewResponse
        {
            Percent = choice.Percent,
            Source = choice.Source,
            RuleId = choice.RuleId,
            FixedFee = resolver.FixedFee(sellerId, when),
        };
    }

    private async Task<CommissionResolver> ResolverAsync(CancellationToken cancellationToken)
    {
        var rules = await finance.ListRulesAsync(true, null, null, null, cancellationToken);
        var tree = await categories.GetAsync(true, cancellationToken);
        var market = await marketplace.GetAsync(cancellationToken);
        return new CommissionResolver(rules, tree, _o.DefaultCommissionPercent, market.CommissionPercent);
    }

    // ---------------------------------------------------------------- Posting

    public async Task<PostingRunResponse> RunPostingAsync(long? sellerOrderId, CancellationToken cancellationToken = default)
    {
        var batch = await orders.ListForPostingAsync(clock.UtcNow, Math.Max(0, _o.PostingGraceHours), Math.Clamp(_o.PostingBatchSize, 1, 1000),
            sellerOrderId, cancellationToken);
        if (batch.SellerOrders.Count == 0) return new PostingRunResponse();

        var resolver = await ResolverAsync(cancellationToken);
        var refunds = batch.Refunds.ToDictionary(r => r.OrderItemId);
        var lines = batch.Lines.ToLookup(l => l.SellerOrderId);
        int posted = 0, failed = 0;
        decimal net = 0;
        var errors = new List<string>();

        foreach (var so in batch.SellerOrders)
        {
            try
            {
                var posting = PostingCalculator.Calculate(so, lines[so.Id].ToList(), refunds, resolver, _o);
                await unitOfWork.BeginAsync(cancellationToken);
                try
                {
                    var result = await finance.PostSellerOrderAsync(posting, cancellationToken);
                    if (result.Posted)
                        await orders.SetFinanceAsync(so.Id, posting.Commission + posting.CommissionGst, posting.Tcs, posting.NetAmount, cancellationToken);
                    await unitOfWork.CommitAsync(cancellationToken);
                    if (result.Posted)
                    {
                        posted++;
                        net += posting.NetAmount;
                    }
                }
                catch
                {
                    await unitOfWork.RollbackAsync(cancellationToken);
                    throw;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed++;
                errors.Add($"{so.SubOrderNumber}: {(ex is BusinessException b ? b.Error.Message : "unexpected error")}");
                logger.LogError(ex, "Ledger posting failed for seller order {SubOrderNumber}.", so.SubOrderNumber);
            }
        }

        if (posted > 0) logger.LogInformation("Finance: posted {Count} seller orders to the seller ledger (net {Net}).", posted, net);
        return new PostingRunResponse { Checked = batch.SellerOrders.Count, Posted = posted, Failed = failed, NetPosted = net, Errors = errors };
    }

    public async Task<PagedResult<PostingResponse>> ListPostingsAsync(long? sellerId, DateOnly? from, DateOnly? to, string? search, PagedRequest paging,
        CancellationToken cancellationToken = default)
    {
        var page = await finance.ListPostingsAsync(sellerId, ReportPeriods.FromUtc(from, _o.UtcOffsetMinutes),
            ReportPeriods.ToUtcExclusive(to, _o.UtcOffsetMinutes), Trim(search), paging, cancellationToken);
        return Map(page, ToResponse);
    }

    // ---------------------------------------------------------------- Ledger and adjustments

    public async Task<PagedResult<LedgerEntryResponse>> ListLedgerAsync(AdminLedgerListQuery q, CancellationToken cancellationToken = default)
    {
        var page = await finance.ListLedgerAsync(new LedgerListFilter
        {
            SellerId = q.SellerId,
            EntryType = q.EntryType,
            Settled = q.Settled,
            From = ReportPeriods.FromUtc(q.From, _o.UtcOffsetMinutes),
            To = ReportPeriods.ToUtcExclusive(q.To, _o.UtcOffsetMinutes),
            Search = Trim(q.Search),
        }, q, cancellationToken);
        return Map(page, e => ToResponse(e, true));
    }

    public async Task<Result<LedgerEntryResponse>> CreateAdjustmentAsync(long adminUserId, CreateAdjustmentRequest request,
        CancellationToken cancellationToken = default)
    {
        var reason = (request.Reason ?? string.Empty).Trim();
        if (reason.Length < 3) return Error.Validation("Finance.ReasonRequired", "Enter the reason for the adjustment (the seller sees it).");
        if (reason.Length > 300) return Error.Validation("Finance.ReasonTooLong", "Keep the reason under 300 characters.");
        var amount = PostingCalculator.Round(request.Amount);
        if (amount == 0) return Error.Validation("Finance.InvalidAmount", "Enter a credit (+) or debit (-) amount.");

        long id;
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            id = await finance.CreateAdjustmentAsync(request.SellerId, amount, reason, Trim(request.SubOrderNumber)?.ToUpperInvariant(), adminUserId,
                cancellationToken);
            await audit.WriteAsync(new AuditWrite(adminUserId, null, "finance.adjustment.created", "ledger", id.ToString(CultureInfo.InvariantCulture),
                null, JsonSerializer.Serialize(new { request.SellerId, amount, reason, request.SubOrderNumber }, Json)), cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }

        var page = await finance.ListLedgerAsync(new LedgerListFilter { SellerId = request.SellerId, EntryType = LedgerEntryType.Adjustment },
            new PagedRequest { PageSize = 5, SortDir = "desc" }, cancellationToken);
        var row = page.Items.FirstOrDefault(e => e.Id == id);
        return row is null ? Error.NotFound("Finance.EntryNotFound", "Ledger entry not found.") : ToResponse(row, true);
    }

    // ---------------------------------------------------------------- Settlements

    public async Task<IReadOnlyList<SettlementListItemResponse>> GenerateSettlementsAsync(long? adminUserId, GenerateSettlementsRequest request,
        CancellationToken cancellationToken = default)
    {
        var periodTo = request.PeriodTo is DateTime p ? Utc(p) : clock.UtcNow;
        var min = request.MinAmount is decimal m && m >= 1 ? m : _o.MinPayoutAmount;

        IReadOnlyList<SettlementRecord> created;
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            created = await finance.GenerateSettlementsAsync(periodTo, request.SellerId, min, _o.IncludeOfficialStore, Trim(request.Note), adminUserId,
                cancellationToken);
            if (created.Count > 0)
            {
                var contacts = await ContactsAsync(created.Select(s => s.SellerId).Distinct().ToList(), cancellationToken);
                foreach (var s in created)
                {
                    if (!contacts.TryGetValue(s.SellerId, out var to)) continue;
                    await outbox.NotifyAsync(TemplateCodes.SellerPayoutGenerated, to, $"/seller/payments/{s.SettlementNumber}", cancellationToken,
                        ("settlementNumber", s.SettlementNumber), ("amount", PricingEngine.Rupees(s.NetAmount)), ("orderCount", OrderPhrase(s.OrderCount)),
                        ("periodTo", LocalDate(s.PeriodTo)), ("bankLast4", s.BankAccountLast4 ?? "----"));
                }
            }
            await audit.WriteAsync(new AuditWrite(adminUserId, adminUserId is null ? "System (weekly run)" : null, "finance.settlements.generated",
                "settlements", null, null, JsonSerializer.Serialize(new
                {
                    periodTo,
                    request.SellerId,
                    minAmount = min,
                    count = created.Count,
                    total = created.Sum(s => s.NetAmount),
                    numbers = created.Select(s => s.SettlementNumber),
                }, Json)), cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }

        if (created.Count > 0)
            logger.LogInformation("Finance: generated {Count} settlements totalling {Total}.", created.Count, created.Sum(s => s.NetAmount));
        return created.Select(ToListItem).ToList();
    }

    public async Task<PagedResult<SettlementListItemResponse>> ListSettlementsAsync(AdminSettlementListQuery q, CancellationToken cancellationToken = default)
    {
        var page = await finance.ListSettlementsAsync(new SettlementListFilter
        {
            SellerId = q.SellerId,
            Status = q.Status,
            From = ReportPeriods.FromUtc(q.From, _o.UtcOffsetMinutes),
            To = ReportPeriods.ToUtcExclusive(q.To, _o.UtcOffsetMinutes),
            Search = Trim(q.Search),
        }, q, cancellationToken);
        return Map(page, ToListItem);
    }

    public async Task<Result<SettlementResponse>> GetSettlementAsync(long id, CancellationToken cancellationToken = default)
    {
        var data = await finance.GetSettlementAsync(id, null, null, cancellationToken);
        return data is null ? SettlementNotFound : ToResponse(data);
    }

    public async Task<Result<SettlementResponse>> MarkPaidAsync(long adminUserId, long id, MarkSettlementPaidRequest request,
        CancellationToken cancellationToken = default)
    {
        var utr = (request.UtrNumber ?? string.Empty).Trim().Replace(" ", string.Empty).ToUpperInvariant();
        if (utr.Length is < 6 or > 40 || !utr.All(char.IsLetterOrDigit))
            return Error.Validation("Finance.UtrRequired", "Enter the bank UTR / reference number (6-40 letters and digits).");
        var paidAt = request.PaidAt is DateTime p ? Utc(p) : clock.UtcNow;
        if (paidAt > clock.UtcNow.AddMinutes(10)) return Error.Validation("Finance.InvalidPaidAt", "The payment date cannot be in the future.");

        SettlementData? data;
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            data = await finance.MarkPaidAsync(id, utr, paidAt, Trim(request.Note), adminUserId, RowVersion.Decode(request.RowVersion), cancellationToken);
            if (data is not null)
            {
                var s = data.Settlement;
                var contacts = await ContactsAsync([s.SellerId], cancellationToken);
                if (contacts.TryGetValue(s.SellerId, out var to))
                    await outbox.NotifyAsync(TemplateCodes.SellerPayoutPaid, to, $"/seller/payments/{s.SettlementNumber}", cancellationToken,
                        ("settlementNumber", s.SettlementNumber), ("amount", PricingEngine.Rupees(s.NetAmount)), ("utr", utr),
                        ("paidOn", LocalDate(paidAt)), ("bankLast4", s.BankAccountLast4 ?? "----"));
                await audit.WriteAsync(new AuditWrite(adminUserId, null, "finance.settlement.paid", "settlements", id.ToString(CultureInfo.InvariantCulture),
                    JsonSerializer.Serialize(new { status = "pending" }, Json),
                    JsonSerializer.Serialize(new { status = "paid", s.SettlementNumber, s.SellerId, s.NetAmount, utr, paidAt }, Json)), cancellationToken);
            }
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
        return data is null ? SettlementNotFound : ToResponse(data);
    }

    public async Task<Result<SettlementResponse>> CancelSettlementAsync(long adminUserId, long id, CancelSettlementRequest request,
        CancellationToken cancellationToken = default)
    {
        var reason = (request.Reason ?? string.Empty).Trim();
        if (reason.Length < 3) return Error.Validation("Finance.ReasonRequired", "Enter why the settlement is cancelled.");

        SettlementData? data;
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            data = await finance.CancelSettlementAsync(id, reason, adminUserId, RowVersion.Decode(request.RowVersion), cancellationToken);
            await audit.WriteAsync(new AuditWrite(adminUserId, null, "finance.settlement.cancelled", "settlements", id.ToString(CultureInfo.InvariantCulture),
                JsonSerializer.Serialize(new { status = "pending" }, Json), JsonSerializer.Serialize(new { status = "cancelled", reason }, Json)),
                cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
        return data is null ? SettlementNotFound : ToResponse(data);
    }

    public async Task<FinanceOverviewResponse> OverviewAsync(CancellationToken cancellationToken = default)
    {
        var (totals, top) = await finance.GetOverviewAsync(clock.UtcNow, 10, cancellationToken);
        return new FinanceOverviewResponse
        {
            Totals = totals,
            TopBalances = top,
            PayoutSchedule = _o.PayoutScheduleText(),
            TcsPercent = _o.TcsPercent,
            CommissionGstPercent = _o.CommissionGstPercent,
            SettlementDelayDays = _o.SettlementDelayDays,
        };
    }

    public async Task<int> RunScheduledSettlementAsync(CancellationToken cancellationToken = default)
    {
        if (!_o.AutoSettlementEnabled) return 0;
        var local = clock.UtcNow.AddMinutes(_o.UtcOffsetMinutes);
        if (local.DayOfWeek != _o.SettlementDayOfWeek || local.Hour < _o.SettlementHourLocal) return 0;

        // The run covers money available up to the start of today (local), so running again later today finds nothing new.
        var cutOff = ReportPeriods.ToUtc(DateOnly.FromDateTime(local), _o.UtcOffsetMinutes);
        var created = await GenerateSettlementsAsync(null, new GenerateSettlementsRequest { PeriodTo = cutOff, Note = "Weekly settlement run" },
            cancellationToken);
        return created.Count;
    }

    // ---------------------------------------------------------------- Statements

    public async Task<Result<StatementResponse>> StatementAsync(long sellerId, StatementQuery query, CancellationToken cancellationToken = default)
    {
        var period = ReportPeriods.MonthToDate(query.From, query.To, clock.UtcNow, _o.UtcOffsetMinutes, _o.MaxReportDays);
        var data = await finance.GetStatementAsync(sellerId, period.FromUtc, period.ToUtc, cancellationToken);
        if (data.Seller is null) return Error.NotFound("Finance.SellerNotFound", "Seller not found.");
        return new StatementResponse
        {
            SellerId = sellerId,
            SellerCode = data.Seller.SellerCode,
            StoreName = data.Seller.StoreName,
            LegalName = data.Seller.LegalName,
            Gstin = data.Seller.Gstin,
            From = period.From,
            To = period.To,
            Totals = data.Totals,
            Entries = data.Entries.Select(e => ToResponse(e, true)).ToList(),
        };
    }

    public async Task<Result<FileDownload>> StatementFileAsync(long sellerId, StatementQuery query, CancellationToken cancellationToken = default)
    {
        var statement = await StatementAsync(sellerId, query, cancellationToken);
        if (statement.IsFailure) return statement.Error;
        var s = statement.Value;
        var name = $"VIENTO-statement-{s.SellerCode}-{s.From:yyyyMMdd}-{s.To:yyyyMMdd}";
        var pdf = string.Equals(query.Format, "pdf", StringComparison.OrdinalIgnoreCase);
        var bytes = pdf ? StatementDocuments.Pdf(s, _o.UtcOffsetMinutes) : StatementDocuments.Csv(s, _o.UtcOffsetMinutes);
        return new FileDownload(new MemoryStream(bytes), pdf ? "application/pdf" : "text/csv", name + (pdf ? ".pdf" : ".csv"));
    }

    // ---------------------------------------------------------------- Seller panel

    public async Task<Result<long>> SellerIdAsync(long userId, CancellationToken cancellationToken = default)
    {
        var seller = await sellers.GetByOwnerAsync(userId, cancellationToken);
        return seller is null ? NotASeller : seller.Id;
    }

    public async Task<Result<SellerBalanceResponse>> MyBalanceAsync(long userId, CancellationToken cancellationToken = default)
    {
        var id = await SellerIdAsync(userId, cancellationToken);
        if (id.IsFailure) return id.Error;
        return await BalanceAsync(id.Value, cancellationToken);
    }

    internal async Task<SellerBalanceResponse> BalanceAsync(long sellerId, CancellationToken cancellationToken)
    {
        var b = await finance.GetBalanceAsync(sellerId, clock.UtcNow, cancellationToken);
        return new SellerBalanceResponse
        {
            Available = b.Available,
            OnHold = b.OnHold,
            NextReleaseAt = b.NextReleaseAt,
            InSettlement = b.InSettlement,
            PendingSettlementCount = b.PendingSettlementCount,
            PaidTotal = b.PaidTotal,
            LastPaidAmount = b.LastPaidAmount,
            LastPaidAt = b.LastPaidAt,
            LastSettlementNumber = b.LastSettlementNumber,
            AwaitingPostingOrders = b.AwaitingPostingOrders,
            AwaitingPostingValue = b.AwaitingPostingValue,
            LifetimeSales = b.LifetimeSales,
            LifetimeRefunds = b.LifetimeRefunds,
            LifetimeCommission = b.LifetimeCommission,
            LifetimeCommissionGst = b.LifetimeCommissionGst,
            LifetimeTcs = b.LifetimeTcs,
            PostedOrders = b.PostedOrders,
            PayoutSchedule = _o.PayoutScheduleText(),
        };
    }

    public async Task<Result<PagedResult<LedgerEntryResponse>>> MyLedgerAsync(long userId, LedgerListQuery q, CancellationToken cancellationToken = default)
    {
        var id = await SellerIdAsync(userId, cancellationToken);
        if (id.IsFailure) return id.Error;
        var page = await finance.ListLedgerAsync(new LedgerListFilter
        {
            SellerId = id.Value,
            EntryType = q.EntryType,
            Settled = q.Settled,
            From = ReportPeriods.FromUtc(q.From, _o.UtcOffsetMinutes),
            To = ReportPeriods.ToUtcExclusive(q.To, _o.UtcOffsetMinutes),
            Search = Trim(q.Search),
        }, q, cancellationToken);
        return Map(page, e => ToResponse(e, true));
    }

    public async Task<Result<PagedResult<SettlementListItemResponse>>> MySettlementsAsync(long userId, SettlementListQuery q,
        CancellationToken cancellationToken = default)
    {
        var id = await SellerIdAsync(userId, cancellationToken);
        if (id.IsFailure) return id.Error;
        var page = await finance.ListSettlementsAsync(new SettlementListFilter
        {
            SellerId = id.Value,
            Status = q.Status,
            From = ReportPeriods.FromUtc(q.From, _o.UtcOffsetMinutes),
            To = ReportPeriods.ToUtcExclusive(q.To, _o.UtcOffsetMinutes),
            Search = Trim(q.Search),
        }, q, cancellationToken);
        return Map(page, ToListItem);
    }

    public async Task<Result<SettlementResponse>> MySettlementAsync(long userId, string settlementNumber, CancellationToken cancellationToken = default)
    {
        var id = await SellerIdAsync(userId, cancellationToken);
        if (id.IsFailure) return id.Error;
        var data = await finance.GetSettlementAsync(null, (settlementNumber ?? string.Empty).Trim().ToUpperInvariant(), id.Value, cancellationToken);
        return data is null ? SettlementNotFound : ToResponse(data);
    }

    public async Task<Result<PagedResult<PostingResponse>>> MyPostingsAsync(long userId, DateOnly? from, DateOnly? to, string? search, PagedRequest paging,
        CancellationToken cancellationToken = default)
    {
        var id = await SellerIdAsync(userId, cancellationToken);
        if (id.IsFailure) return id.Error;
        return await ListPostingsAsync(id.Value, from, to, search, paging, cancellationToken);
    }

    public async Task<Result<StatementResponse>> MyStatementAsync(long userId, StatementQuery query, CancellationToken cancellationToken = default)
    {
        var id = await SellerIdAsync(userId, cancellationToken);
        if (id.IsFailure) return id.Error;
        return await StatementAsync(id.Value, query, cancellationToken);
    }

    public async Task<Result<FileDownload>> MyStatementFileAsync(long userId, StatementQuery query, CancellationToken cancellationToken = default)
    {
        var id = await SellerIdAsync(userId, cancellationToken);
        if (id.IsFailure) return id.Error;
        return await StatementFileAsync(id.Value, query, cancellationToken);
    }

    // ---------------------------------------------------------------- COD remittances

    public async Task<CodCollectionListResponse> ListCodAsync(CodCollectionListQuery q, CancellationToken cancellationToken = default)
    {
        var (page, totals) = await cod.ListAsync(q.Remitted, ReportPeriods.FromUtc(q.From, _o.UtcOffsetMinutes),
            ReportPeriods.ToUtcExclusive(q.To, _o.UtcOffsetMinutes), Trim(q.Search), q, cancellationToken);
        return new CodCollectionListResponse { Page = page, Totals = totals };
    }

    public async Task<Result<CodRemittedResponse>> MarkCodRemittedAsync(long adminUserId, MarkCodRemittedRequest request,
        CancellationToken cancellationToken = default)
    {
        var ids = request.Ids.Where(i => i > 0).Distinct().ToList();
        if (ids.Count == 0) return Error.Validation("Payments.NothingSelected", "Select at least one collection.");
        if (ids.Count > 500) return Error.Validation("Payments.TooMany", "Mark up to 500 collections at a time.");
        var reference = (request.RemittanceRef ?? string.Empty).Trim().ToUpperInvariant();
        if (reference.Length is < 4 or > 60) return Error.Validation("Payments.RemittanceRefRequired", "Enter the courier remittance reference or bank UTR.");
        var at = request.RemittedAt is DateTime r ? Utc(r) : clock.UtcNow;

        var result = await cod.MarkRemittedAsync(ids, reference, at, cancellationToken);
        await audit.WriteAsync(new AuditWrite(adminUserId, null, "finance.cod.remitted", "cod-collections", null, null,
            JsonSerializer.Serialize(new { ids, reference, at, result.Updated, result.Amount }, Json)), cancellationToken);
        return result;
    }

    // ---------------------------------------------------------------- Helpers

    private static string OrderPhrase(int orders) => orders switch
    {
        0 => "adjustments",
        1 => "1 order",
        _ => $"{orders.ToString(CultureInfo.InvariantCulture)} orders",
    };

    private async Task<Dictionary<long, NotificationRecipient>> ContactsAsync(IReadOnlyList<long> sellerIds, CancellationToken cancellationToken)
    {
        var map = new Dictionary<long, NotificationRecipient>();
        var contacts = await publicSellers.GetContactsAsync(sellerIds, cancellationToken);
        foreach (var c in contacts)
        {
            var summary = await sellers.GetByIdAsync(c.SellerId, cancellationToken);
            map[c.SellerId] = new NotificationRecipient(summary?.OwnerUserId, c.OwnerMobileE164, c.Email, c.OwnerFirstName ?? c.StoreName);
        }
        return map;
    }

    private string LocalDate(DateTime utc) => utc.AddMinutes(_o.UtcOffsetMinutes).ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private static DateTime Utc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static PagedResult<TOut> Map<TIn, TOut>(PagedResult<TIn> page, Func<TIn, TOut> map) =>
        new(page.Items.Select(map).ToList(), page.TotalCount, page.PageNumber, page.PageSize);

    internal static string Label(LedgerEntryType type) => type switch
    {
        LedgerEntryType.Sale => "Sale",
        LedgerEntryType.Refund => "Refund",
        LedgerEntryType.Commission => "Commission",
        LedgerEntryType.CommissionGst => "GST on commission",
        LedgerEntryType.Tcs => "TCS",
        LedgerEntryType.ShippingFee => "Shipping",
        LedgerEntryType.Adjustment => "Adjustment",
        LedgerEntryType.Payout => "Payout",
        LedgerEntryType.ForwardShipping => "Shipping charge",
        LedgerEntryType.RtoShipping => "RTO charge",
        LedgerEntryType.ReturnShipping => "Return shipping (your share)",
        _ => type.ToString(),
    };

    private static CommissionRuleResponse ToResponse(CommissionRuleRecord r, DateTime now) => new()
    {
        Id = r.Id,
        Scope = r.Scope,
        CategoryId = r.CategoryId,
        CategoryName = r.CategoryName,
        SellerId = r.SellerId,
        SellerName = r.SellerName,
        SellerCode = r.SellerCode,
        Percent = r.Percent,
        FixedFee = r.FixedFee,
        EffectiveFrom = r.EffectiveFrom,
        EffectiveTo = r.EffectiveTo,
        IsActive = r.IsActive,
        IsCurrent = r.IsActive && r.EffectiveFrom <= now && (r.EffectiveTo is null || r.EffectiveTo > now),
        Note = r.Note,
        CreatedAt = r.CreatedAt,
        UpdatedAt = r.UpdatedAt,
        RowVersion = RowVersion.Encode(r.RowVer),
    };

    private static PostingResponse ToResponse(PostingRecord p) => new()
    {
        SellerOrderId = p.SellerOrderId,
        SellerId = p.SellerId,
        SellerCode = p.SellerCode,
        SellerName = p.SellerName,
        OrderNumber = p.OrderNumber,
        SubOrderNumber = p.SubOrderNumber,
        PlacedAt = p.PlacedAt,
        DeliveredAt = p.DeliveredAt,
        ReturnWindowEndAt = p.ReturnWindowEndAt,
        SaleAmount = p.SaleAmount,
        RefundAmount = p.RefundAmount,
        TaxableValue = p.TaxableValue,
        Commission = p.Commission,
        CommissionGst = p.CommissionGst,
        Tcs = p.Tcs,
        TcsPercent = p.TcsPercent,
        ShippingCredit = p.ShippingCredit,
        NetAmount = p.NetAmount,
        CodFeeAmount = p.CodFeeAmount,
        ForwardShippingDeduction = p.ForwardShippingDeduction,
        RtoShippingDeduction = p.RtoShippingDeduction,
        ReturnShippingDeduction = p.ReturnShippingDeduction,
        IsRto = p.IsRto,
        Lines = PostingCalculator.ReadDetail(p.Detail),
        PostedAt = p.PostedAt,
    };

    internal static LedgerEntryResponse ToResponse(LedgerEntryRecord e, bool withBalance) => new()
    {
        Id = e.Id,
        SellerId = e.SellerId,
        SellerCode = e.SellerCode,
        SellerName = e.SellerName,
        EntryType = e.EntryType,
        EntryLabel = Label(e.EntryType),
        Amount = e.Amount,
        Balance = withBalance ? e.Balance : null,
        Description = e.Description,
        OrderNumber = e.OrderNumber,
        SubOrderNumber = e.SubOrderNumber,
        AvailableOn = e.AvailableOn,
        SettlementNumber = e.SettlementNumber,
        SettlementStatus = e.SettlementStatus,
        CreatedAt = e.CreatedAt,
    };

    private static SettlementListItemResponse ToListItem(SettlementRecord s) => new()
    {
        Id = s.Id,
        SettlementNumber = s.SettlementNumber,
        SellerId = s.SellerId,
        SellerCode = s.SellerCode,
        SellerName = s.SellerName,
        PeriodFrom = s.PeriodFrom,
        PeriodTo = s.PeriodTo,
        EntryCount = s.EntryCount,
        OrderCount = s.OrderCount,
        Gross = s.Gross,
        Deductions = s.Deductions,
        NetAmount = s.NetAmount,
        Status = s.Status,
        BankAccountLast4 = s.BankAccountLast4,
        BankIfsc = s.BankIfsc,
        UtrNumber = s.UtrNumber,
        PaidAt = s.PaidAt,
        CreatedAt = s.CreatedAt,
    };

    private static SettlementResponse ToResponse(SettlementData d)
    {
        var s = d.Settlement;
        // The Payout entry is the transfer itself, not part of what the settlement pays.
        var paid = d.Entries.Where(e => e.EntryType != LedgerEntryType.Payout).ToList();
        return new SettlementResponse
        {
            Id = s.Id,
            SettlementNumber = s.SettlementNumber,
            SellerId = s.SellerId,
            SellerCode = s.SellerCode,
            SellerName = s.SellerName,
            PeriodFrom = s.PeriodFrom,
            PeriodTo = s.PeriodTo,
            EntryCount = s.EntryCount,
            OrderCount = s.OrderCount,
            Gross = s.Gross,
            Deductions = s.Deductions,
            NetAmount = s.NetAmount,
            Status = s.Status,
            BankHolderName = s.BankHolderName,
            BankAccountLast4 = s.BankAccountLast4,
            BankIfsc = s.BankIfsc,
            BankName = s.BankName,
            UtrNumber = s.UtrNumber,
            PaidAt = s.PaidAt,
            Note = s.Note,
            CreatedAt = s.CreatedAt,
            Breakdown = paid.GroupBy(e => e.EntryType).OrderBy(g => g.Key)
                .Select(g => new SettlementBreakdownLine { EntryType = g.Key, Label = Label(g.Key), Amount = g.Sum(e => e.Amount), Count = g.Count() })
                .ToList(),
            Entries = d.Entries.Select(e => ToResponse(e, false)).ToList(),
            Orders = d.Orders,
            RowVersion = RowVersion.Encode(s.RowVer),
        };
    }
}

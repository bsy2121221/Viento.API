using Viento.DataAccess.Execution;
using Viento.DataAccess.IRepositories.Finance;
using Viento.Models.Finance;

namespace Viento.DataAccess.Repositories.Finance;

internal sealed class MarketplaceConfigRepository(IStoredProcedureExecutor sp) : IMarketplaceConfigRepository
{
    public async Task<MarketplaceSettings> GetAsync(CancellationToken cancellationToken = default) =>
        await sp.QuerySingleOrDefaultAsync<MarketplaceSettings>("[finance].[usp_MarketplaceConfig_Get]", null, cancellationToken)
        ?? MarketplaceSettings.Defaults;

    public async Task<MarketplaceSettings> SaveAsync(MarketplaceSettings v, byte[]? rowVer, long byUserId, CancellationToken cancellationToken = default) =>
        await sp.QuerySingleOrDefaultAsync<MarketplaceSettings>("[finance].[usp_MarketplaceConfig_Save]", new
        {
            v.CommissionPercent,
            v.CodFeeAmount,
            v.CustomerReturnShippingSharePercent,
            v.SellerReturnShippingSharePercent,
            v.FreeDeliveryForCustomers,
            v.RtoChargePercentOfForward,
            RowVer = rowVer,
            ByUserId = byUserId,
        }, cancellationToken) ?? MarketplaceSettings.Defaults;
}

internal sealed class ShippingCostRepository(IStoredProcedureExecutor sp) : IShippingCostRepository
{
    public Task<IReadOnlyList<ShippingEstimateCandidate>> ListForEstimateAsync(long? orderId, int top, int maxAttempts, int maxAgeDays,
        CancellationToken cancellationToken = default) =>
        sp.QueryAsync<ShippingEstimateCandidate>("[ordering].[usp_SellerOrder_ListForShippingEstimate]", new
        {
            OrderId = orderId,
            Top = top,
            MaxAttempts = maxAttempts,
            MaxAgeDays = maxAgeDays,
        }, cancellationToken);

    public Task SetSellerOrderCostAsync(long sellerOrderId, decimal? estimatedCost = null, decimal? actualCost = null, decimal? rtoCost = null,
        string? courierName = null, bool failedAttempt = false, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[ordering].[usp_SellerOrder_SetShippingCost]", new
        {
            SellerOrderId = sellerOrderId,
            EstimatedCost = estimatedCost,
            ActualCost = actualCost,
            RtoCost = rtoCost,
            CourierName = courierName is { Length: > 100 } ? courierName[..100] : courierName,
            FailedAttempt = failedAttempt,
        }, cancellationToken);

    public Task<ReturnShippingCostRecord?> SetReturnCostAsync(long returnRequestId, decimal reverseCost, decimal customerDeduction, decimal sellerDeduction,
        CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<ReturnShippingCostRecord>("[ordering].[usp_Return_SetShippingCost]", new
        {
            ReturnRequestId = returnRequestId,
            ReverseCost = reverseCost,
            CustomerDeduction = customerDeduction,
            SellerDeduction = sellerDeduction,
        }, cancellationToken);
}

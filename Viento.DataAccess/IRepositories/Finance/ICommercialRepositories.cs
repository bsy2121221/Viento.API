using Viento.Models.Finance;

namespace Viento.DataAccess.IRepositories.Finance;

/// <summary>finance.MarketplaceConfig: the marketplace commercial rules (single row).</summary>
public interface IMarketplaceConfigRepository
{
    Task<MarketplaceSettings> GetAsync(CancellationToken cancellationToken = default);
    Task<MarketplaceSettings> SaveAsync(MarketplaceSettings values, byte[]? rowVer, long byUserId, CancellationToken cancellationToken = default);
}

/// <summary>ordering procedures that store courier costs per seller order (forward estimate/actual, RTO) and per return.</summary>
public interface IShippingCostRepository
{
    Task<IReadOnlyList<ShippingEstimateCandidate>> ListForEstimateAsync(long? orderId, int top, int maxAttempts, int maxAgeDays,
        CancellationToken cancellationToken = default);

    Task SetSellerOrderCostAsync(long sellerOrderId, decimal? estimatedCost = null, decimal? actualCost = null, decimal? rtoCost = null,
        string? courierName = null, bool failedAttempt = false, CancellationToken cancellationToken = default);

    Task<ReturnShippingCostRecord?> SetReturnCostAsync(long returnRequestId, decimal reverseCost, decimal customerDeduction, decimal sellerDeduction,
        CancellationToken cancellationToken = default);
}

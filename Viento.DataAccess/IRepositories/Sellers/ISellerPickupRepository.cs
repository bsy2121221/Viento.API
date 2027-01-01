using Viento.Models.Sellers;

namespace Viento.DataAccess.IRepositories.Sellers;

/// <summary>sellers.SellerPickupLocations: the seller's own pickup location at the shipping aggregator.</summary>
public interface ISellerPickupRepository
{
    Task<SellerPickupLocationRecord?> GetAsync(long sellerId, CancellationToken cancellationToken = default);

    Task<SellerPickupLocationRecord> SaveAsync(long sellerId, SellerPickupLocationWrite values, long? byUserId,
        CancellationToken cancellationToken = default);

    /// <summary>Sellers to (re)register now; existing rows returned are leased for <paramref name="leaseMinutes"/>.</summary>
    Task<IReadOnlyList<long>> ListDueAsync(int top, int maxAttempts, bool includeLocal, int leaseMinutes,
        CancellationToken cancellationToken = default);
}

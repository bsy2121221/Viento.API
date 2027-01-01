using Viento.DataAccess.Execution;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Sellers;

namespace Viento.DataAccess.Repositories.Sellers;

internal sealed class SellerPickupRepository(IStoredProcedureExecutor sp) : ISellerPickupRepository
{
    public Task<SellerPickupLocationRecord?> GetAsync(long sellerId, CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<SellerPickupLocationRecord>("[sellers].[usp_SellerPickup_Get]", new { SellerId = sellerId }, cancellationToken);

    public async Task<SellerPickupLocationRecord> SaveAsync(long sellerId, SellerPickupLocationWrite values, long? byUserId,
        CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<SellerPickupLocationRecord>("[sellers].[usp_SellerPickup_Save]", new
        {
            SellerId = sellerId,
            values.Provider,
            values.Nickname,
            values.Revision,
            values.ProviderPickupId,
            Status = (byte)values.Status,
            values.AddressHash,
            values.Pincode,
            values.Attempts,
            LastError = values.LastError is { Length: > 500 } e ? e[..500] : values.LastError,
            values.NextAttemptAt,
            values.Attempted,
            ByUserId = byUserId,
        }, cancellationToken))!;

    public Task<IReadOnlyList<long>> ListDueAsync(int top, int maxAttempts, bool includeLocal, int leaseMinutes,
        CancellationToken cancellationToken = default) =>
        sp.QueryAsync<long>("[sellers].[usp_SellerPickup_ListDue]",
            new { Top = top, MaxAttempts = maxAttempts, IncludeLocal = includeLocal, LeaseMinutes = leaseMinutes }, cancellationToken);
}

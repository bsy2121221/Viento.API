using Microsoft.Extensions.Logging;
using Viento.DataAccess.IRepositories.Finance;
using Viento.Models.Common;
using Viento.Models.Finance;
using Viento.Services.People;

namespace Viento.Services.Finance;

/// <summary>
/// The marketplace commercial rules (finance.MarketplaceConfig), cached for a short time because the cart and checkout
/// read them on every request. Saving clears the cache on this server; other servers pick the change up within
/// <see cref="CacheSeconds"/>.
/// </summary>
public interface IMarketplaceSettingsService
{
    Task<MarketplaceSettings> GetAsync(CancellationToken cancellationToken = default);
    Task<MarketplaceSettingsResponse> GetResponseAsync(CancellationToken cancellationToken = default);
    Task<Result<MarketplaceSettingsResponse>> SaveAsync(long adminUserId, SaveMarketplaceSettingsRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Process-wide cache of the settings row (singleton).</summary>
internal sealed class MarketplaceSettingsCache
{
    private readonly object _gate = new();
    private MarketplaceSettings? _value;
    private DateTime _expiresAt;

    public bool TryGet(DateTime now, out MarketplaceSettings value)
    {
        lock (_gate)
        {
            value = _value!;
            return _value is not null && _expiresAt > now;
        }
    }

    public void Set(MarketplaceSettings value, DateTime expiresAt)
    {
        lock (_gate)
        {
            _value = value;
            _expiresAt = expiresAt;
        }
    }

    public MarketplaceSettings? LastKnown
    {
        get
        {
            lock (_gate) return _value;
        }
    }

    public void Clear()
    {
        lock (_gate) _expiresAt = DateTime.MinValue;
    }
}

internal sealed class MarketplaceSettingsService(
    IMarketplaceConfigRepository repository,
    MarketplaceSettingsCache cache,
    IClock clock,
    ILogger<MarketplaceSettingsService> logger) : IMarketplaceSettingsService
{
    public const int CacheSeconds = 60;

    public async Task<MarketplaceSettings> GetAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        if (cache.TryGet(now, out var cached)) return cached;
        try
        {
            var value = await repository.GetAsync(cancellationToken);
            cache.Set(value, now.AddSeconds(CacheSeconds));
            return value;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The table may not be deployed yet (API released before the SQL script): keep checkout working on the
            // last known values or the agreed defaults, and retry shortly.
            logger.LogWarning(ex, "Marketplace settings could not be read; using {Source}.", cache.LastKnown is null ? "the defaults" : "the last known values");
            var fallback = cache.LastKnown ?? MarketplaceSettings.Defaults;
            cache.Set(fallback, now.AddSeconds(10));
            return fallback;
        }
    }

    public async Task<MarketplaceSettingsResponse> GetResponseAsync(CancellationToken cancellationToken = default) =>
        ToResponse(await repository.GetAsync(cancellationToken));

    public async Task<Result<MarketplaceSettingsResponse>> SaveAsync(long adminUserId, SaveMarketplaceSettingsRequest r,
        CancellationToken cancellationToken = default)
    {
        if (r.CommissionPercent is < 0 or > 50) return Error.Validation("Finance.InvalidCommission", "Commission must be between 0% and 50%.");
        if (r.CodFeeAmount is < 0 or > 1000) return Error.Validation("Finance.InvalidCodFee", "The COD fee must be between ₹0 and ₹1,000.");
        if (r.CustomerReturnShippingSharePercent is < 0 or > 100 || r.SellerReturnShippingSharePercent is < 0 or > 100
            || r.CustomerReturnShippingSharePercent + r.SellerReturnShippingSharePercent != 100m)
            return Error.Validation("Finance.InvalidShares", "The buyer and seller shares of the return shipping must add up to 100%.");
        if (r.RtoChargePercentOfForward is < 0 or > 200)
            return Error.Validation("Finance.InvalidRtoPercent", "The RTO charge must be between 0% and 200% of the forward charge.");

        var saved = await repository.SaveAsync(new MarketplaceSettings
        {
            CommissionPercent = PostingCalculator.Round(r.CommissionPercent),
            CodFeeAmount = PostingCalculator.Round(r.CodFeeAmount),
            CustomerReturnShippingSharePercent = PostingCalculator.Round(r.CustomerReturnShippingSharePercent),
            SellerReturnShippingSharePercent = PostingCalculator.Round(r.SellerReturnShippingSharePercent),
            FreeDeliveryForCustomers = r.FreeDeliveryForCustomers,
            RtoChargePercentOfForward = PostingCalculator.Round(r.RtoChargePercentOfForward),
        }, RowVersion.Decode(r.RowVersion), adminUserId, cancellationToken);

        cache.Clear();
        logger.LogInformation("Marketplace settings changed by user {UserId}: commission {Commission}%, COD fee {CodFee} per seller, return shipping {Buyer}/{Seller}, free delivery {Free}.",
            adminUserId, saved.CommissionPercent, saved.CodFeeAmount, saved.CustomerReturnShippingSharePercent, saved.SellerReturnShippingSharePercent,
            saved.FreeDeliveryForCustomers);
        return ToResponse(saved);
    }

    private static MarketplaceSettingsResponse ToResponse(MarketplaceSettings s) => new()
    {
        CommissionPercent = s.CommissionPercent,
        CodFeeAmount = s.CodFeeAmount,
        CustomerReturnShippingSharePercent = s.CustomerReturnShippingSharePercent,
        SellerReturnShippingSharePercent = s.SellerReturnShippingSharePercent,
        FreeDeliveryForCustomers = s.FreeDeliveryForCustomers,
        RtoChargePercentOfForward = s.RtoChargePercentOfForward,
        UpdatedAt = s.UpdatedAt,
        RowVersion = s.RowVer is { Length: > 0 } ? RowVersion.Encode(s.RowVer) : null,
    };
}

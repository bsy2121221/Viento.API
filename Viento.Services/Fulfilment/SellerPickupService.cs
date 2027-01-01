using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.DataAccess.IRepositories.Catalog;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Common;
using Viento.Models.Fulfilment;
using Viento.Models.Sellers;

namespace Viento.Services.Fulfilment;

/// <summary>
/// Meesho-like per-seller pickup: each approved marketplace seller gets their own pickup location at the aggregator
/// ("VTO-{SellerCode}"), so the courier collects from the seller. The official store books from the platform location
/// (Shipping:Shiprocket:PickupLocation). Nothing here ever blocks approval or booking: failures are stored
/// (PendingRetry) and retried by the background job; bookings fall back to the platform location meanwhile.
/// </summary>
public interface ISellerPickupService
{
    /// <summary>The seller's pickup location and the nickname bookings use right now.</summary>
    Task<Result<SellerPickupLocationResponse>> GetAsync(long sellerId, CancellationToken cancellationToken = default);

    /// <summary>The signed-in seller's own pickup location (seller panel).</summary>
    Task<Result<SellerPickupLocationResponse>> GetForOwnerAsync(long ownerUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Registers the seller's pickup location now. <paramref name="force"/> (admin retry) also retries Failed / Skipped
    /// rows and re-registers a synced one. Provider failures are returned as a stored status, not as an error.
    /// </summary>
    Task<Result<SellerPickupLocationResponse>> SyncAsync(long sellerId, long? byUserId, bool force, CancellationToken cancellationToken = default);

    /// <summary>Called right after approval / reinstatement (Shipping:Shiprocket:SyncPickupOnApprove). Never throws.</summary>
    Task OnApprovedAsync(long sellerId, long byUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// With Shipping:Shiprocket:FailApprovalIfPickupSyncFails = true and a real aggregator: registers before the status
    /// changes and returns the error when Shiprocket rejects the address. Otherwise always succeeds without a call.
    /// </summary>
    Task<Result> RegisterBeforeApprovalAsync(long sellerId, long byUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The pickup_location for a forward / replacement booking: the seller's own nickname when usable, the platform
    /// location for the official store, else the platform location with a warning. Never empty, never throws.
    /// </summary>
    Task<string> ResolveForBookingAsync(SellerShippingProfile profile, CancellationToken cancellationToken = default);

    /// <summary>Background job: registers what is pending or due for a retry. Returns the number registered.</summary>
    Task<int> SyncDueAsync(CancellationToken cancellationToken = default);
}

internal sealed class SellerPickupService(
    ISellerPickupRepository pickups,
    IPublicSellerRepository sellerInfo,
    ISellerRepository sellers,
    IShippingProvider provider,
    IOptions<ShippingOptions> options,
    ILogger<SellerPickupService> logger) : ISellerPickupService
{
    private readonly ShippingOptions _shipping = options.Value;
    private ShiprocketOptions Sr => _shipping.Shiprocket;

    private static readonly Error NotFound = Error.NotFound("Sellers.NotFound", "Seller not found.");

    private string PlatformLocation => string.IsNullOrWhiteSpace(Sr.PickupLocation) ? "Primary" : Sr.PickupLocation.Trim();

    /// <summary>A real aggregator call is possible (Shiprocket with credentials).</summary>
    private bool IsRealProvider => provider is ShiprocketProvider && provider.IsAvailable;

    /// <summary>Automatic registration for the provider in use (Shiprocket / Simulated flags; never for "none").</summary>
    private bool AutoRegister => provider switch
    {
        ShiprocketProvider => Sr.AutoRegisterSellerPickup,
        SimulatedShippingProvider => _shipping.Simulated.AutoRegisterSellerPickup,
        _ => false,
    };

    private int MaxAttempts => Math.Max(1, Sr.PickupSyncMaxAttempts);

    // ---------------------------------------------------------------- Public

    public async Task<Result<SellerPickupLocationResponse>> GetAsync(long sellerId, CancellationToken cancellationToken = default)
    {
        var profile = await sellerInfo.GetShippingProfileAsync(sellerId, cancellationToken);
        if (profile is null) return NotFound;
        var row = profile.Seller.IsOfficialStore ? null : await TryGetAsync(sellerId, cancellationToken);
        return Map(profile, row);
    }

    public async Task<Result<SellerPickupLocationResponse>> GetForOwnerAsync(long ownerUserId, CancellationToken cancellationToken = default)
    {
        var seller = await sellers.GetByOwnerAsync(ownerUserId, cancellationToken);
        return seller is null ? NotFound : await GetAsync(seller.Id, cancellationToken);
    }

    public async Task<Result<SellerPickupLocationResponse>> SyncAsync(long sellerId, long? byUserId, bool force,
        CancellationToken cancellationToken = default)
    {
        var profile = await sellerInfo.GetShippingProfileAsync(sellerId, cancellationToken);
        if (profile is null) return NotFound;
        if (profile.Seller.IsOfficialStore)
            return Error.Conflict("Sellers.OfficialStorePickup", $"The official store books from the platform pickup location \"{PlatformLocation}\".");
        if (profile.Pickup is null)
            return Error.Conflict("Shipping.NoPickupAddress", "The seller has no pickup address.");

        var existing = await pickups.GetAsync(sellerId, cancellationToken);
        var row = await SyncCoreAsync(profile, existing, byUserId, force, cancellationToken);
        return Map(profile, row);
    }

    public async Task OnApprovedAsync(long sellerId, long byUserId, CancellationToken cancellationToken = default)
    {
        if (!Sr.SyncPickupOnApprove) return;
        try
        {
            var result = await SyncAsync(sellerId, byUserId, force: false, cancellationToken);
            if (result.IsSuccess)
                logger.LogInformation("Seller {SellerId} pickup location {Nickname}: {Status}.", sellerId, result.Value.Nickname, result.Value.Status);
            else if (result.Error.Code != "Sellers.OfficialStorePickup")
                logger.LogWarning("Seller {SellerId} pickup location not registered on approval: {Error}", sellerId, result.Error.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Approval is already committed; the background job registers the location later.
            logger.LogWarning(ex, "Seller {SellerId} pickup location registration on approval failed; it will be retried.", sellerId);
        }
    }

    public async Task<Result> RegisterBeforeApprovalAsync(long sellerId, long byUserId, CancellationToken cancellationToken = default)
    {
        if (!Sr.FailApprovalIfPickupSyncFails || !Sr.SyncPickupOnApprove || !IsRealProvider || !AutoRegister) return Result.Success();

        var result = await SyncAsync(sellerId, byUserId, force: false, cancellationToken);
        if (result.IsFailure)
            return result.Error.Code == "Sellers.OfficialStorePickup" ? Result.Success() : result.Error;
        return result.Value.Status == SellerPickupStatus.Synced
            ? Result.Success()
            : Error.Conflict("Sellers.PickupSyncFailed",
                "Shiprocket did not accept the seller's pickup address, so the seller was not approved: "
                + (result.Value.LastError ?? "unknown error") + " Ask the seller to correct the pickup address, or retry.");
    }

    public async Task<string> ResolveForBookingAsync(SellerShippingProfile profile, CancellationToken cancellationToken = default)
    {
        if (profile.Seller.IsOfficialStore) return PlatformLocation;
        try
        {
            var row = await pickups.GetAsync(profile.Seller.SellerId, cancellationToken);
            var pickup = profile.Pickup;

            if (row is not null && IsUsable(row))
            {
                if (pickup is not null && Sr.SyncPickupOnAddressChange && AddressChanged(row, profile, pickup))
                {
                    // The seller moved: register the new address now. On failure keep booking from the old location.
                    var synced = await SyncCoreAsync(profile, row, null, force: false, cancellationToken);
                    if (IsUsable(synced) && !AddressChanged(synced, profile, pickup)) return synced.Nickname;
                    logger.LogWarning("Seller {SellerCode} pickup address changed but the new location is not registered yet ({Error}); booking from {Nickname}.",
                        profile.Seller.SellerCode, synced.LastError, row.Nickname);
                }
                return row.Nickname;
            }

            // Not registered yet (or never at this provider): try once inline, the job keeps retrying after that.
            if (pickup is not null && AutoRegister && row?.Status is not SellerPickupStatus.Failed)
            {
                var synced = await SyncCoreAsync(profile, row, null, force: false, cancellationToken);
                if (IsUsable(synced)) return synced.Nickname;
                row = synced;
            }

            logger.LogWarning("Seller {SellerCode} has no usable pickup location ({Status}: {Error}); booking from the platform location {Platform}.",
                profile.Seller.SellerCode, row?.Status, row?.LastError, PlatformLocation);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // E.g. SellerPickup_Deploy.sql not run yet. Booking must still work.
            logger.LogWarning(ex, "Could not resolve the pickup location of seller {SellerCode}; booking from the platform location {Platform}.",
                profile.Seller.SellerCode, PlatformLocation);
        }
        return PlatformLocation;
    }

    public async Task<int> SyncDueAsync(CancellationToken cancellationToken = default)
    {
        if (!AutoRegister) return 0;
        // Shiprocket without credentials: nothing can succeed, so leave the rows Pending until it is configured.
        if (provider is ShiprocketProvider && !provider.IsAvailable) return 0;

        IReadOnlyList<long> due;
        try
        {
            due = await pickups.ListDueAsync(20, MaxAttempts, includeLocal: IsRealProvider, leaseMinutes: 10, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Seller pickup sync skipped (run Scripts/SellerPickup_Deploy.sql?): {Message}", ex.Message);
            return 0;
        }

        var registered = 0;
        foreach (var sellerId in due)
        {
            try
            {
                var profile = await sellerInfo.GetShippingProfileAsync(sellerId, cancellationToken);
                if (profile is null || profile.Seller.IsOfficialStore || profile.Pickup is null) continue;
                var existing = await pickups.GetAsync(sellerId, cancellationToken);
                // Simulated / Skipped rows are picked up when a real provider is configured: register them for real.
                var force = IsRealProvider && existing?.Status is SellerPickupStatus.Simulated or SellerPickupStatus.Skipped;
                var row = await SyncCoreAsync(profile, existing, null, force, cancellationToken);
                if (row.Status is SellerPickupStatus.Synced or SellerPickupStatus.Simulated) registered++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Seller {SellerId} pickup sync failed.", sellerId);
            }
        }
        return registered;
    }

    // ---------------------------------------------------------------- Core

    /// <summary>
    /// Registers (or re-registers after an address change) and stores the outcome. A changed address that was already
    /// registered gets the next revision (new nickname: Shiprocket cannot edit addresses through the API). On failure
    /// the last registered nickname is kept so bookings still collect from the seller.
    /// </summary>
    private async Task<SellerPickupLocationRecord> SyncCoreAsync(SellerShippingProfile profile, SellerPickupLocationRecord? existing,
        long? byUserId, bool force, CancellationToken cancellationToken)
    {
        var pickup = profile.Pickup!;
        var hash = Fingerprint(profile, pickup);
        var changed = existing?.AddressHash is { } h && !h.AsSpan().SequenceEqual(hash);
        var registeredHere = existing is not null && IsUsable(existing);

        if (existing is not null && !force)
        {
            if (registeredHere && (!changed || !Sr.SyncPickupOnAddressChange)) return existing;
            if (existing.Status == SellerPickupStatus.Failed) return existing;
        }

        // Only a nickname already registered at this provider must not be reused for a new address.
        var revision = existing?.Revision ?? 1;
        if (existing is not null && changed && registeredHere)
            revision++;

        PickupRegistration outcome;
        if (!AutoRegister && !force)
            outcome = new PickupRegistration(SellerPickupStatus.Skipped, null, null);
        else
        {
            outcome = await provider.RegisterPickupAsync(Request(profile, pickup, Nickname(profile.Seller.SellerCode, revision)), cancellationToken);
            if (outcome.NicknameTaken)
            {
                revision++;
                outcome = await provider.RegisterPickupAsync(Request(profile, pickup, Nickname(profile.Seller.SellerCode, revision)), cancellationToken);
            }
        }

        SellerPickupLocationWrite write;
        if (outcome.Status is SellerPickupStatus.Synced or SellerPickupStatus.Simulated or SellerPickupStatus.Skipped)
        {
            write = new SellerPickupLocationWrite
            {
                Provider = provider.Name,
                Nickname = Nickname(profile.Seller.SellerCode, revision),
                Revision = revision,
                ProviderPickupId = outcome.ProviderPickupId,
                Status = outcome.Status,
                AddressHash = hash,
                Pincode = pickup.Pincode,
                Attempted = outcome.Status != SellerPickupStatus.Skipped,
            };
        }
        else
        {
            var failed = outcome.Status == SellerPickupStatus.PendingRetry;
            var attempts = failed ? (force ? 1 : (existing?.Attempts ?? 0) + 1) : existing?.Attempts ?? 0;
            var status = failed && attempts >= MaxAttempts ? SellerPickupStatus.Failed : outcome.Status;
            var delay = Math.Min(12 * 60, Math.Max(1, Sr.PickupSyncRetryMinutes) * Math.Pow(2, Math.Max(0, attempts - 1)));
            // Keep the location that is registered (old address) so bookings still collect from the seller.
            var keep = existing is not null && registeredHere;
            write = new SellerPickupLocationWrite
            {
                Provider = keep ? existing!.Provider : provider.Name,
                Nickname = keep ? existing!.Nickname : Nickname(profile.Seller.SellerCode, revision),
                Revision = keep ? existing!.Revision : revision,
                ProviderPickupId = keep ? existing!.ProviderPickupId : null,
                Status = status,
                AddressHash = keep ? existing!.AddressHash : hash,
                Pincode = keep ? existing!.Pincode : pickup.Pincode,
                Attempts = attempts,
                LastError = outcome.Error,
                NextAttemptAt = failed && status != SellerPickupStatus.Failed ? DateTime.UtcNow.AddMinutes(delay) : null,
                Attempted = failed,
            };
        }

        var saved = await pickups.SaveAsync(profile.Seller.SellerId, write, byUserId, cancellationToken);
        if (saved.Status is SellerPickupStatus.PendingRetry or SellerPickupStatus.Failed)
            logger.LogWarning("Seller {SellerCode} pickup location {Nickname} not registered ({Status}, attempt {Attempts}): {Error}",
                profile.Seller.SellerCode, write.Nickname, saved.Status, saved.Attempts, saved.LastError);
        else
            logger.LogInformation("Seller {SellerCode} pickup location {Nickname}: {Status}.", profile.Seller.SellerCode, saved.Nickname, saved.Status);
        return saved;
    }

    /// <summary>
    /// Bookable from this row with the provider in use: registered at it (SyncedAt set), or still Synced. A Simulated
    /// row is not usable for Shiprocket (the nickname does not exist there).
    /// </summary>
    private bool IsUsable(SellerPickupLocationRecord row) =>
        row.SyncedAt is not null
        && string.Equals(row.Provider, provider.Name, StringComparison.OrdinalIgnoreCase)
        && row.Status is SellerPickupStatus.Synced or SellerPickupStatus.Simulated or SellerPickupStatus.PendingRetry or SellerPickupStatus.Failed;

    private static bool AddressChanged(SellerPickupLocationRecord row, SellerShippingProfile profile, SellerProfileAddressRecord pickup) =>
        row.AddressHash is { } h && !h.AsSpan().SequenceEqual(Fingerprint(profile, pickup));

    private async Task<SellerPickupLocationRecord?> TryGetAsync(long sellerId, CancellationToken cancellationToken)
    {
        try
        {
            return await pickups.GetAsync(sellerId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Could not read the pickup location of seller {SellerId} (run Scripts/SellerPickup_Deploy.sql?): {Message}", sellerId, ex.Message);
            return null;
        }
    }

    private SellerPickupLocationResponse Map(SellerShippingProfile profile, SellerPickupLocationRecord? row) => new()
    {
        SellerId = profile.Seller.SellerId,
        IsOfficialStore = profile.Seller.IsOfficialStore,
        Provider = row?.Provider ?? provider.Name,
        Nickname = profile.Seller.IsOfficialStore ? PlatformLocation : row?.Nickname,
        BookingNickname = !profile.Seller.IsOfficialStore && row is not null && IsUsable(row) ? row.Nickname : PlatformLocation,
        Status = row?.Status,
        ProviderPickupId = row?.ProviderPickupId,
        Pincode = row?.Pincode ?? profile.Pickup?.Pincode,
        Attempts = row?.Attempts ?? 0,
        LastError = row?.LastError,
        LastAttemptAt = row?.LastAttemptAt,
        NextAttemptAt = row?.NextAttemptAt,
        SyncedAt = row?.SyncedAt,
        AddressChanged = row is not null && profile.Pickup is not null && AddressChanged(row, profile, profile.Pickup),
    };

    // ---------------------------------------------------------------- Helpers

    /// <summary>"{prefix}-{SellerCode}" (revision 1) or "{prefix}-{SellerCode}-{revision}"; letters, digits and hyphens, max 36.</summary>
    internal string Nickname(string sellerCode, int revision)
    {
        var prefix = new string((Sr.SellerPickupNicknamePrefix ?? string.Empty).Where(char.IsAsciiLetterOrDigit).ToArray());
        if (prefix.Length == 0) prefix = "VTO";
        if (prefix.Length > 10) prefix = prefix[..10];
        var code = new string(sellerCode.Trim().Where(char.IsAsciiLetterOrDigit).ToArray());
        var name = revision > 1 ? $"{prefix}-{code}-{revision}" : $"{prefix}-{code}";
        return name.Length > 36 ? name[..36] : name;
    }

    private PickupLocationRequest Request(SellerShippingProfile profile, SellerProfileAddressRecord a, string nickname)
    {
        // Shiprocket wants the house / shop number and street in "address" (at least 10 characters).
        var rest = string.Join(", ", new[] { a.Line2, a.Landmark }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
        var line1 = a.Line1.Trim();
        if (line1.Length < 10 && rest.Length > 0)
        {
            line1 = $"{line1}, {rest}";
            rest = string.Empty;
        }
        var email = !string.IsNullOrWhiteSpace(profile.Seller.SupportEmail) ? profile.Seller.SupportEmail.Trim() : Sr.SellerPickupFallbackEmail;
        return new PickupLocationRequest(nickname, a.ContactName, a.ContactMobile, email, line1, rest.Length == 0 ? null : rest, a.City, a.StateName,
            a.Pincode);
    }

    /// <summary>SHA-256 of the pickup address and its contact (name, phone) as registered: detects a changed pickup address.</summary>
    internal static byte[] Fingerprint(SellerShippingProfile profile, SellerProfileAddressRecord a)
    {
        static string N(string? s) => (s ?? string.Empty).Trim().ToUpperInvariant();
        var text = string.Join('|', N(a.ContactName), new string((a.ContactMobile ?? string.Empty).Where(char.IsDigit).ToArray()), N(a.Line1), N(a.Line2),
            N(a.Landmark), N(a.City), N(a.StateCode), N(a.Pincode));
        return SHA256.HashData(Encoding.UTF8.GetBytes(text));
    }
}

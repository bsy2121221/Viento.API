namespace Viento.Models.Sellers;

/// <summary>Values match sellers.SellerPickupLocations.Status.</summary>
public enum SellerPickupStatus : byte
{
    /// <summary>Not tried yet, or the aggregator is not configured (no credentials).</summary>
    Pending = 1,

    /// <summary>Registered at the aggregator (Shiprocket).</summary>
    Synced = 2,

    /// <summary>Simulated provider: the nickname is assigned locally only.</summary>
    Simulated = 3,

    /// <summary>Automatic registration is off, or no aggregator is used (self-ship).</summary>
    Skipped = 4,

    /// <summary>The last attempt failed; the background job tries again.</summary>
    PendingRetry = 5,

    /// <summary>Gave up after the maximum attempts. An admin can retry.</summary>
    Failed = 6,
}

/// <summary>sellers.usp_SellerPickup_Get / _Save row.</summary>
public sealed class SellerPickupLocationRecord
{
    public long SellerId { get; init; }
    public string Provider { get; init; } = string.Empty;
    public string Nickname { get; init; } = string.Empty;
    public int Revision { get; init; }
    public long? ProviderPickupId { get; init; }
    public SellerPickupStatus Status { get; init; }
    public byte[]? AddressHash { get; init; }
    public string? Pincode { get; init; }
    public int Attempts { get; init; }
    public string? LastError { get; init; }
    public DateTime? LastAttemptAt { get; init; }
    public DateTime? NextAttemptAt { get; init; }
    public DateTime? SyncedAt { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}

/// <summary>Values written by sellers.usp_SellerPickup_Save.</summary>
public sealed record SellerPickupLocationWrite
{
    public required string Provider { get; init; }
    public required string Nickname { get; init; }
    public int Revision { get; init; } = 1;
    public long? ProviderPickupId { get; init; }
    public SellerPickupStatus Status { get; init; }
    public byte[]? AddressHash { get; init; }
    public string? Pincode { get; init; }
    public int Attempts { get; init; }
    public string? LastError { get; init; }
    public DateTime? NextAttemptAt { get; init; }

    /// <summary>True when the provider was actually called (stamps LastAttemptAt).</summary>
    public bool Attempted { get; init; }
}

/// <summary>
/// The pickup location parcels of this seller are booked from (admin seller page, seller shipping page).
/// Official store: <c>IsOfficialStore</c> = true and <c>Nickname</c> = the platform location (Shipping:Shiprocket:PickupLocation).
/// </summary>
public sealed class SellerPickupLocationResponse
{
    public long SellerId { get; init; }
    public bool IsOfficialStore { get; init; }

    /// <summary>shiprocket, simulated or none.</summary>
    public string Provider { get; init; } = string.Empty;

    /// <summary>Null = not registered yet (bookings use the platform location meanwhile).</summary>
    public string? Nickname { get; init; }

    /// <summary>The nickname bookings use right now.</summary>
    public string BookingNickname { get; init; } = string.Empty;

    /// <summary>Null for the official store (no row).</summary>
    public SellerPickupStatus? Status { get; init; }

    public long? ProviderPickupId { get; init; }
    public string? Pincode { get; init; }
    public int Attempts { get; init; }
    public string? LastError { get; init; }
    public DateTime? LastAttemptAt { get; init; }
    public DateTime? NextAttemptAt { get; init; }
    public DateTime? SyncedAt { get; init; }

    /// <summary>The seller's pickup address differs from the one registered (a re-sync is due).</summary>
    public bool AddressChanged { get; init; }
}

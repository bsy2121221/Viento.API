namespace Viento.Services.Fulfilment;

/// <summary>Bound from the "Fulfilment" section: seller SLA, refunds, returns and the background job.</summary>
public sealed class FulfilmentOptions
{
    public const string SectionName = "Fulfilment";

    /// <summary>A seller must accept a new order within this many hours, or it is cancelled and refunded automatically.</summary>
    public int AcceptSlaHours { get; set; } = 48;

    public bool AutoCancelEnabled { get; set; } = true;

    /// <summary>How often the background job runs (SLA auto-cancel, refund retries, tracking checks).</summary>
    public int MaintenanceIntervalSeconds { get; set; } = 120;

    /// <summary>Gateway refunds are tried this many times before they wait for the admin.</summary>
    public int RefundMaxAttempts { get; set; } = 5;

    public int RefundRetryAfterSeconds { get; set; } = 300;

    /// <summary>A refund the gateway accepted is checked again after this many minutes if no webhook arrived.</summary>
    public int RefundCheckAfterMinutes { get; set; } = 30;

    /// <summary>Aggregator parcels without a tracking update for this long are checked with the provider.</summary>
    public int TrackingPollMinutes { get; set; } = 120;

    public int MaxReturnImages { get; set; } = 5;
    public long MaxReturnImageBytes { get; set; } = 5 * 1024 * 1024;
}

/// <summary>Bound from the "Shipping" section.</summary>
public sealed class ShippingOptions
{
    public const string SectionName = "Shipping";

    /// <summary>
    /// "Simulated" (development: AWBs, labels and tracking are generated locally), "Shiprocket", or "None" (sellers ship
    /// with their own courier and enter the AWB).
    /// </summary>
    public string Provider { get; set; } = "Simulated";

    public ShiprocketOptions Shiprocket { get; set; } = new();
    public SimulatedShippingOptions Simulated { get; set; } = new();

    public bool IsShiprocket => string.Equals(Provider, "Shiprocket", StringComparison.OrdinalIgnoreCase);
    public bool IsNone => string.Equals(Provider, "None", StringComparison.OrdinalIgnoreCase);
}

public sealed class ShiprocketOptions
{
    /// <summary>The API user created in Shiprocket (Settings > API). Keep the password in user secrets / Key Vault.</summary>
    public string Email { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string BaseUrl { get; set; } = "https://apiv2.shiprocket.in/v1/external/";

    /// <summary>
    /// The platform (VIENTO warehouse) pickup location nickname. It must exist in the Shiprocket panel
    /// (Settings > Pickup Addresses). The official store always books from it; marketplace sellers book from their own
    /// location ("{SellerPickupNicknamePrefix}-{SellerCode}") and fall back to this one only while theirs is not usable.
    /// </summary>
    public string PickupLocation { get; set; } = "Primary";

    /// <summary>Token entered in the Shiprocket webhook settings; sent back in the x-api-key header.</summary>
    public string WebhookToken { get; set; } = string.Empty;

    /// <summary>Register each approved marketplace seller's pickup address as their own Shiprocket pickup location.</summary>
    public bool AutoRegisterSellerPickup { get; set; } = true;

    /// <summary>Nickname prefix: "VTO" gives "VTO-{SellerCode}" ("VTO-{SellerCode}-2" after a pickup address change).</summary>
    public string SellerPickupNicknamePrefix { get; set; } = "VTO";

    /// <summary>Email sent with a seller pickup location when the seller has no support email (Shiprocket requires one).</summary>
    public string SellerPickupFallbackEmail { get; set; } = "orders@vientobazar.com";

    /// <summary>Register the pickup location right when the admin approves (or reinstates) the seller.</summary>
    public bool SyncPickupOnApprove { get; set; } = true;

    /// <summary>
    /// Register a new pickup location when the seller's pickup address differs from the registered one (checked at
    /// booking time, by the background job and by the admin sync action). Shiprocket cannot edit an address via the API.
    /// </summary>
    public bool SyncPickupOnAddressChange { get; set; } = true;

    /// <summary>
    /// True = approval is refused when Shiprocket rejects the pickup address (registered before the status changes).
    /// False (default) = the seller is approved anyway and the registration is retried in the background.
    /// </summary>
    public bool FailApprovalIfPickupSyncFails { get; set; }

    /// <summary>Failed registrations are retried this many times (then Failed: an admin can retry).</summary>
    public int PickupSyncMaxAttempts { get; set; } = 5;

    /// <summary>Wait before the first retry; doubles after each failure (capped at 12 hours).</summary>
    public int PickupSyncRetryMinutes { get; set; } = 15;
}

public sealed class SimulatedShippingOptions
{
    /// <summary>Token the simulated tracking webhooks carry (x-api-key), like Shiprocket.</summary>
    public string WebhookToken { get; set; } = "dev-only-simulated-shipping-token";

    /// <summary>
    /// Assign each approved seller a local pickup nickname (status Simulated), the same way Shiprocket registration
    /// would, so approval, booking and the UI run the per-seller path without any API call.
    /// </summary>
    public bool AutoRegisterSellerPickup { get; set; } = true;

    /// <summary>Simulated rate card (development only): charge for the first 500 g.</summary>
    public decimal RateFirstHalfKg { get; set; } = 45m;

    /// <summary>Each further 500 g.</summary>
    public decimal RatePerExtraHalfKg { get; set; } = 30m;

    /// <summary>Added for cash on delivery parcels.</summary>
    public decimal CodCharge { get; set; } = 30m;

    /// <summary>Return pickups cost this much more than the forward freight.</summary>
    public decimal ReturnSurchargePercent { get; set; } = 20m;
}

/// <summary>Bound from "Shipping:Costs": when and how courier rates are quoted for the seller ledger.</summary>
public sealed class ShippingCostOptions
{
    public const string SectionName = "Shipping:Costs";

    /// <summary>Quote each seller parcel's forward rate right after the order is placed (else only the background sweep does).</summary>
    public bool EstimateOnOrderPlaced { get; set; } = true;

    /// <summary>Longest time the order placement waits for the rate quotes (the background sweep retries what is missing).</summary>
    public int EstimateTimeoutSeconds { get; set; } = 8;

    /// <summary>Failed quotes per seller order before the sweep gives up (the booked rate is still recorded at AWB time).</summary>
    public int MaxEstimateAttempts { get; set; } = 5;

    /// <summary>The sweep only looks at seller orders placed in the last this many days.</summary>
    public int EstimateMaxAgeDays { get; set; } = 7;

    public int SweepBatchSize { get; set; } = 50;
}

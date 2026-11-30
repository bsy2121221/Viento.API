namespace Viento.Services.Commerce;

/// <summary>Bound from the "Checkout" section. Delivery, COD and cart rules (move to admin settings in Phase 6).</summary>
public sealed class CheckoutOptions
{
    public const string SectionName = "Checkout";

    /// <summary>Delivery charge per seller parcel (each seller ships separately).</summary>
    public decimal ShippingFeePerSeller { get; set; } = 99m;

    /// <summary>A seller's parcel ships free when its items (after discount) reach this amount.</summary>
    public decimal FreeShippingThreshold { get; set; } = 2000m;

    public bool CodEnabled { get; set; } = true;

    /// <summary>Added to the order total for cash on delivery.</summary>
    public decimal CodFee { get; set; } = 49m;

    /// <summary>Largest order (including the COD fee) that can be paid in cash.</summary>
    public decimal CodMaxOrderValue { get; set; } = 50000m;

    /// <summary>How long stock is held once the buyer reaches the order summary.</summary>
    public int ReservationMinutes { get; set; } = 15;

    /// <summary>How long stock is held once an online payment is started.</summary>
    public int PaymentWindowMinutes { get; set; } = 30;

    public int MaxQtyPerLine { get; set; } = 10;
    public int MaxCartLines { get; set; } = 50;
    public int MaxWishlistItems { get; set; } = 200;

    /// <summary>
    /// The PIN master holds only a sample of India's PIN codes, so by default an address with a PIN code that is not in
    /// people.Pincodes can still be delivered to (prepaid only). Set false once the full India Post list is imported.
    /// </summary>
    public bool AllowUnlistedPincodes { get; set; } = true;

    public int DeliveryDaysMin { get; set; } = 3;
    public int DeliveryDaysMax { get; set; } = 7;

    /// <summary>How often the background job releases expired reservations and checks pending payments.</summary>
    public int MaintenanceIntervalSeconds { get; set; } = 60;
}

/// <summary>Bound from the "Payments" section.</summary>
public sealed class PaymentOptions
{
    public const string SectionName = "Payments";

    /// <summary>"Simulated" (development, no keys needed) or "Razorpay".</summary>
    public string Gateway { get; set; } = "Simulated";

    /// <summary>Name shown in the payment window.</summary>
    public string BusinessName { get; set; } = "VIENTO";

    public RazorpayOptions Razorpay { get; set; } = new();
    public SimulatedGatewayOptions Simulated { get; set; } = new();

    /// <summary>Pending payments older than this are checked with the gateway (missed webhook fallback).</summary>
    public int ReconcileAfterSeconds { get; set; } = 120;

    /// <summary>Pending payments older than this are given up (Expired).</summary>
    public int ReconcileMaxAgeHours { get; set; } = 24;

    public bool IsRazorpay => string.Equals(Gateway, "Razorpay", StringComparison.OrdinalIgnoreCase);
}

public sealed class RazorpayOptions
{
    /// <summary>rzp_test_... in test mode. Public: sent to the browser.</summary>
    public string KeyId { get; set; } = string.Empty;

    /// <summary>Secret. Never sent to the browser; keep it in user secrets / Key Vault.</summary>
    public string KeySecret { get; set; } = string.Empty;

    /// <summary>The secret entered when creating the webhook in the Razorpay dashboard.</summary>
    public string WebhookSecret { get; set; } = string.Empty;

    public string BaseUrl { get; set; } = "https://api.razorpay.com/v1/";
}

public sealed class SimulatedGatewayOptions
{
    /// <summary>Signs simulated webhooks exactly like Razorpay does (HMAC-SHA256 of the body).</summary>
    public string WebhookSecret { get; set; } = "dev-only-simulated-webhook-secret";
}

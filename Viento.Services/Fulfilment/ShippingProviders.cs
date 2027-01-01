using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.Models.Common;
using Viento.Models.Fulfilment;
using Viento.Models.Sellers;

namespace Viento.Services.Fulfilment;

/// <summary>What is booked with the provider: one parcel.</summary>
internal sealed record ShipmentBooking(
    ShipmentDirection Direction,
    string Reference,
    DateTime OrderDate,
    ParcelAddress From,
    ParcelAddress To,
    IReadOnlyList<BookingLine> Lines,
    bool IsCod,
    decimal CodAmount,
    decimal DeclaredValue,
    int WeightGrams,
    decimal LengthCm,
    decimal BreadthCm,
    decimal HeightCm,
    string? PickupLocation = null);

/// <summary>
/// A seller pickup location to register with the aggregator (Shiprocket POST settings/company/addpickup).
/// Line1 must hold the house / shop number and street (Shiprocket requires it in "address").
/// </summary>
internal sealed record PickupLocationRequest(
    string Nickname,
    string ContactName,
    string Phone,
    string Email,
    string Line1,
    string? Line2,
    string City,
    string State,
    string Pincode);

/// <summary>Outcome of a registration. NicknameTaken = the nickname exists at the provider with a different address.</summary>
internal sealed record PickupRegistration(SellerPickupStatus Status, long? ProviderPickupId, string? Error,
    bool NicknameTaken = false);

internal sealed record BookingLine(string Name, string Sku, int Qty, decimal UnitPrice, string? Hsn, decimal GstRate);

internal sealed record BookedShipment(
    string? ProviderOrderId,
    string? ProviderShipmentId,
    string Awb,
    string CourierName,
    string? TrackingUrl,
    string? LabelUrl,
    byte[]? LabelPdf,
    DateTime? PickupScheduledAt,
    int? CourierCompanyId = null);

/// <summary>
/// A courier rate question for one seller parcel: from that seller's pickup PIN code to the buyer (or back, IsReturn).
/// PreferredCourierId / PreferredCourierName pick the booked courier's rate (actual cost) instead of the recommended one.
/// </summary>
internal sealed record ShippingRateRequest(
    string PickupPincode,
    string DeliveryPincode,
    int WeightGrams,
    bool IsCod,
    decimal DeclaredValue,
    bool IsReturn,
    int? PreferredCourierId = null,
    string? PreferredCourierName = null);

/// <summary>The courier charge for a parcel (GST included, as Shiprocket reports it). RtoRate is null when not reported.</summary>
internal sealed record ShippingRateQuote(decimal Rate, decimal? RtoRate, string? CourierName, int? CourierId);

/// <summary>A tracking scan in provider-neutral form. DedupKey identifies the scan (replays are ignored).</summary>
internal sealed record ProviderTrackingEvent(ShipmentStatus? Status, string ProviderStatus, string? Location, string? Description, DateTime At, string DedupKey);

internal sealed record ProviderTrackingUpdate(string Awb, IReadOnlyList<ProviderTrackingEvent> Events);

/// <summary>
/// The shipping aggregator: books parcels (AWB, label, pickup), cancels them and reports tracking.
/// Shiprocket in production, the simulated provider in development, or none (sellers self-ship).
/// Tracking webhooks of both real and simulated providers use Shiprocket's format and its x-api-key token check.
/// </summary>
internal interface IShippingProvider
{
    /// <summary>"shiprocket", "simulated" or "none" (stored on shipments and used in the webhook URL).</summary>
    string Name { get; }

    bool IsAvailable { get; }

    Task<BookedShipment> BookAsync(ShipmentBooking booking, CancellationToken cancellationToken);

    /// <summary>Courier rate for one parcel (Shiprocket GET courier/serviceability). Null = no courier / not available.</summary>
    Task<ShippingRateQuote?> QuoteAsync(ShippingRateRequest request, CancellationToken cancellationToken);

    Task CancelAsync(ShipmentRecord shipment, CancellationToken cancellationToken);

    Task<IReadOnlyList<ProviderTrackingEvent>> TrackAsync(string awb, CancellationToken cancellationToken);

    bool VerifyWebhook(string? token);

    /// <summary>
    /// Registers a seller's pickup location. Never throws for provider errors: the result carries the status
    /// (Synced, Simulated, Skipped, Pending = not configured, PendingRetry = failed) and the error text.
    /// </summary>
    Task<PickupRegistration> RegisterPickupAsync(PickupLocationRequest request, CancellationToken cancellationToken);
}

/// <summary>Shiprocket tracking format (webhook body and the track API), shared by the simulated provider.</summary>
internal static class ShiprocketFormat
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>Maps Shiprocket's status text to a shipment status. Null = informational scan.</summary>
    public static ShipmentStatus? MapStatus(string? text)
    {
        var s = (text ?? string.Empty).Trim().ToUpperInvariant().Replace('_', ' ');
        if (s.Length == 0) return null;
        if (s.StartsWith("RTO", StringComparison.Ordinal))
            return s.Contains("DELIVERED", StringComparison.Ordinal) ? ShipmentStatus.RtoDelivered : ShipmentStatus.RtoInitiated;
        if (s.Contains("CANCEL", StringComparison.Ordinal)) return ShipmentStatus.Cancelled;
        if (s.Contains("OUT FOR DELIVERY", StringComparison.Ordinal)) return ShipmentStatus.OutForDelivery;
        if (s.Contains("UNDELIVERED", StringComparison.Ordinal) || s.Contains("FAILED", StringComparison.Ordinal) || s.Contains("NDR", StringComparison.Ordinal))
            return ShipmentStatus.DeliveryFailed;
        if (s == "DELIVERED" || s.EndsWith(" DELIVERED", StringComparison.Ordinal)) return ShipmentStatus.Delivered;
        if (s.Contains("OUT FOR PICKUP", StringComparison.Ordinal) || s.Contains("PICKUP SCHEDULED", StringComparison.Ordinal)
            || s.Contains("PICKUP GENERATED", StringComparison.Ordinal) || s.Contains("PICKUP QUEUED", StringComparison.Ordinal)
            || s.Contains("AWB ASSIGNED", StringComparison.Ordinal) || s.Contains("LABEL GENERATED", StringComparison.Ordinal))
            return ShipmentStatus.PickupScheduled;
        if (s.Contains("PICKED UP", StringComparison.Ordinal) || s.Contains("SHIPPED", StringComparison.Ordinal) || s.Contains("IN TRANSIT", StringComparison.Ordinal)
            || s.Contains("REACHED", StringComparison.Ordinal) || s.Contains("HUB", StringComparison.Ordinal))
            return ShipmentStatus.InTransit;
        return null;
    }

    public static string StatusText(ShipmentStatus status) => status switch
    {
        ShipmentStatus.PickupScheduled => "PICKUP SCHEDULED",
        ShipmentStatus.InTransit => "IN TRANSIT",
        ShipmentStatus.OutForDelivery => "OUT FOR DELIVERY",
        ShipmentStatus.Delivered => "DELIVERED",
        ShipmentStatus.DeliveryFailed => "UNDELIVERED",
        ShipmentStatus.RtoInitiated => "RTO INITIATED",
        ShipmentStatus.RtoDelivered => "RTO DELIVERED",
        ShipmentStatus.Cancelled => "CANCELED",
        _ => "AWB ASSIGNED",
    };

    public static DateTime ParseTime(string? value)
    {
        // Shiprocket sends India time ("2026-12-01 14:05:00" or "01 12 2026 14:05:00"); store UTC.
        string[] formats = ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "dd MM yyyy HH:mm:ss", "dd-MM-yyyy HH:mm:ss", "yyyy-MM-ddTHH:mm:ss"];
        if (!string.IsNullOrWhiteSpace(value)
            && DateTime.TryParseExact(value.Trim(), formats, Invariant, DateTimeStyles.None, out var ist))
            return DateTime.SpecifyKind(ist.AddMinutes(-330), DateTimeKind.Utc);
        if (DateTimeOffset.TryParse(value, Invariant, DateTimeStyles.AssumeUniversal, out var any)) return any.UtcDateTime;
        return DateTime.UtcNow;
    }

    /// <summary>Webhook body: { awb, current_status, current_timestamp, scans: [ { date, activity, location, sr-status-label } ] }.</summary>
    public static ProviderTrackingUpdate? ParseWebhook(string body)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return null;
        }

        var awb = root?["awb"]?.ToString();
        if (string.IsNullOrWhiteSpace(awb)) return null;

        // Our simulated webhooks carry an event id; replaying the same id must be ignored.
        var eventId = root?["event_id"]?.ToString();
        var events = new List<ProviderTrackingEvent>();
        var i = 0;
        foreach (var scan in root?["scans"]?.AsArray() ?? [])
        {
            if (scan is null) continue;
            var label = scan["sr-status-label"]?.ToString() ?? scan["status"]?.ToString();
            var activity = scan["activity"]?.ToString();
            var date = scan["date"]?.ToString();
            events.Add(new ProviderTrackingEvent(MapStatus(label) ?? MapStatus(activity), label ?? activity ?? "SCAN", scan["location"]?.ToString(), activity,
                ParseTime(date), Key(eventId is null ? $"scan|{date}|{label}|{activity}" : $"evt|{eventId}|scan|{i}")));
            i++;
        }

        // The current status is the authoritative one (scans can be partial). Skipped when the latest scan already says it.
        var current = root?["current_status"]?.ToString() ?? root?["shipment_status"]?.ToString();
        var timestamp = root?["current_timestamp"]?.ToString();
        var latest = events.OrderBy(e => e.At).LastOrDefault();
        if (!string.IsNullOrWhiteSpace(current) && (latest is null || latest.Status != MapStatus(current)))
            events.Add(new ProviderTrackingEvent(MapStatus(current), current, root?["location"]?.ToString(), Title(current), ParseTime(timestamp),
                Key(eventId is null ? $"current|{current}|{timestamp}" : $"evt|{eventId}|current")));

        return new ProviderTrackingUpdate(awb.Trim(), events.OrderBy(e => e.At).ToList());
    }

    /// <summary>Shiprocket-format webhook body (used by the simulated provider).</summary>
    public static string BuildWebhook(string awb, ShipmentStatus status, string? location, DateTime at, string? eventId)
    {
        var ist = at.AddMinutes(330).ToString("yyyy-MM-dd HH:mm:ss", Invariant);
        var text = StatusText(status);
        var root = new JsonObject
        {
            ["awb"] = awb,
            ["current_status"] = text,
            ["current_timestamp"] = ist,
            ["location"] = location,
            ["event_id"] = eventId,
            ["scans"] = new JsonArray(new JsonObject
            {
                ["date"] = ist,
                ["activity"] = Title(text) + (eventId is null ? "" : $" ({eventId})"),
                ["location"] = location,
                ["sr-status-label"] = text,
            }),
        };
        return root.ToJsonString();
    }

    public static string Title(string text) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.Trim().ToLowerInvariant());

    public static string Key(string value) =>
        "sr:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..40];
}

/// <summary>No aggregator configured: sellers ship with their own courier (self-ship) and update the status themselves.</summary>
internal sealed class NoShippingProvider : IShippingProvider
{
    private static readonly Error NotConfigured =
        Error.Validation("Shipping.NotConfigured", "Courier booking is not set up. Choose self-ship and enter your courier and AWB.");

    public string Name => "none";
    public bool IsAvailable => false;

    public Task<BookedShipment> BookAsync(ShipmentBooking booking, CancellationToken cancellationToken) => throw new BusinessException(NotConfigured);

    /// <summary>No aggregator: VIENTO does not pay a courier, so there is no cost to pass on.</summary>
    public Task<ShippingRateQuote?> QuoteAsync(ShippingRateRequest request, CancellationToken cancellationToken) =>
        Task.FromResult<ShippingRateQuote?>(null);

    public Task CancelAsync(ShipmentRecord shipment, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<IReadOnlyList<ProviderTrackingEvent>> TrackAsync(string awb, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ProviderTrackingEvent>>([]);
    public bool VerifyWebhook(string? token) => false;

    /// <summary>Sellers self-ship: nothing to register.</summary>
    public Task<PickupRegistration> RegisterPickupAsync(PickupLocationRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new PickupRegistration(SellerPickupStatus.Skipped, null, null));
}

/// <summary>
/// Development provider: no account, no real courier. Booking returns an AWB (SIM + 10 digits), the courier
/// "VIENTO Express (simulated)" and a generated PDF label; pickup is scheduled for the next day. Tracking scans are
/// sent with POST shipping/simulated/{awb}/events, which posts a Shiprocket-format webhook with the token to the
/// webhook endpoint, so the real webhook path (token check, replay protection, order updates) is exercised.
/// </summary>
internal sealed class SimulatedShippingProvider(IOptions<ShippingOptions> options) : IShippingProvider
{
    private static readonly ConcurrentDictionary<string, List<ProviderTrackingEvent>> Scans = new();

    public string Name => "simulated";
    public bool IsAvailable => true;
    public string WebhookToken => options.Value.Simulated.WebhookToken;
    public const string CourierName = "VIENTO Express (simulated)";

    public Task<BookedShipment> BookAsync(ShipmentBooking booking, CancellationToken cancellationToken)
    {
        var awb = "SIM" + RandomNumberGenerator.GetInt32(100000, 999999).ToString(CultureInfo.InvariantCulture)
                        + RandomNumberGenerator.GetInt32(1000, 9999).ToString(CultureInfo.InvariantCulture);
        var label = DocumentPdf.Label(booking, awb, CourierName);
        var pickup = DateTime.UtcNow.Date.AddDays(1).AddHours(5.5); // 11:00 India time tomorrow
        return Task.FromResult(new BookedShipment("SIMO-" + booking.Reference, "SIMS-" + awb, awb, CourierName, null, null, label, pickup));
    }

    /// <summary>
    /// Development rate card (Shipping:Simulated): base charge for the first 500 g, then per extra 500 g; COD adds the COD
    /// charge; a return pickup costs <c>ReturnSurchargePercent</c> more. RTO = the forward freight without the COD charge.
    /// </summary>
    public Task<ShippingRateQuote?> QuoteAsync(ShippingRateRequest request, CancellationToken cancellationToken)
    {
        var o = options.Value.Simulated;
        var slabs = Math.Max(1, (int)Math.Ceiling(Math.Max(1, request.WeightGrams) / 500m));
        var freight = o.RateFirstHalfKg + o.RatePerExtraHalfKg * (slabs - 1);
        if (request.IsReturn) freight = Math.Round(freight * (100m + o.ReturnSurchargePercent) / 100m, 2, MidpointRounding.AwayFromZero);
        var rate = freight + (request.IsCod && !request.IsReturn ? o.CodCharge : 0m);
        return Task.FromResult<ShippingRateQuote?>(new ShippingRateQuote(rate, freight, CourierName, 1));
    }

    public Task CancelAsync(ShipmentRecord shipment, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<IReadOnlyList<ProviderTrackingEvent>> TrackAsync(string awb, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ProviderTrackingEvent>>(Scans.TryGetValue(awb, out var list) ? list.ToList() : []);

    public bool VerifyWebhook(string? token) => TokenMatches(WebhookToken, token);

    /// <summary>No API call: the nickname is only assigned locally (Shipping:Simulated:AutoRegisterSellerPickup).</summary>
    public Task<PickupRegistration> RegisterPickupAsync(PickupLocationRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new PickupRegistration(options.Value.Simulated.AutoRegisterSellerPickup
            ? SellerPickupStatus.Simulated
            : SellerPickupStatus.Skipped, null, null));

    public static bool TokenMatches(string expected, string? given)
    {
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(given)) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(given.Trim()));
    }
}

/// <summary>
/// Shiprocket API (https://apidocs.shiprocket.in). Login with the API user (token cached for 9 days), create an adhoc
/// order, assign an AWB (Shiprocket picks the recommended courier), generate the label and request pickup. Returns use
/// the return order API. Tracking arrives by webhook (x-api-key = WebhookToken), with the track API as fallback.
/// Not tested against a live Shiprocket account yet: check it in their sandbox before go-live.
/// </summary>
internal sealed class ShiprocketProvider(HttpClient http, IOptions<ShippingOptions> options, ILogger<ShiprocketProvider> logger) : IShippingProvider
{
    private readonly ShiprocketOptions _options = options.Value.Shiprocket;
    private static readonly SemaphoreSlim TokenLock = new(1, 1);
    private static string? _token;
    private static DateTime _tokenExpiresAt;

    public string Name => "shiprocket";
    public bool IsAvailable => !string.IsNullOrWhiteSpace(_options.Email) && !string.IsNullOrWhiteSpace(_options.Password);

    public async Task<BookedShipment> BookAsync(ShipmentBooking b, CancellationToken cancellationToken)
    {
        var isReturn = b.Direction == ShipmentDirection.ReturnPickup;
        var items = new JsonArray(b.Lines.Select(l => (JsonNode)new JsonObject
        {
            ["name"] = l.Name,
            ["sku"] = l.Sku,
            ["units"] = l.Qty,
            ["selling_price"] = l.UnitPrice,
            ["hsn"] = l.Hsn,
            ["tax"] = l.GstRate,
        }).ToArray());

        var order = isReturn
            ? new JsonObject
            {
                ["order_id"] = b.Reference,
                ["order_date"] = Ist(b.OrderDate),
                ["pickup_customer_name"] = b.From.Name,
                ["pickup_address"] = b.From.Address,
                ["pickup_city"] = b.From.City,
                ["pickup_state"] = b.From.State,
                ["pickup_country"] = "India",
                ["pickup_pincode"] = b.From.Pincode,
                ["pickup_phone"] = Phone(b.From.Mobile),
                ["shipping_customer_name"] = b.To.Name,
                ["shipping_address"] = b.To.Address,
                ["shipping_city"] = b.To.City,
                ["shipping_state"] = b.To.State,
                ["shipping_country"] = "India",
                ["shipping_pincode"] = b.To.Pincode,
                ["shipping_phone"] = Phone(b.To.Mobile),
                ["order_items"] = items,
                ["payment_method"] = "Prepaid",
                ["sub_total"] = b.DeclaredValue,
                ["length"] = b.LengthCm,
                ["breadth"] = b.BreadthCm,
                ["height"] = b.HeightCm,
                ["weight"] = Math.Round(b.WeightGrams / 1000m, 3),
            }
            : new JsonObject
            {
                ["order_id"] = b.Reference,
                ["order_date"] = Ist(b.OrderDate),
                // The seller's own location (resolved by SellerPickupService); the platform one when not given.
                ["pickup_location"] = string.IsNullOrWhiteSpace(b.PickupLocation) ? _options.PickupLocation : b.PickupLocation,
                ["billing_customer_name"] = b.To.Name,
                ["billing_last_name"] = "",
                ["billing_address"] = b.To.Address,
                ["billing_city"] = b.To.City,
                ["billing_pincode"] = b.To.Pincode,
                ["billing_state"] = b.To.State,
                ["billing_country"] = "India",
                ["billing_email"] = b.To.Email ?? "orders@viento.in",
                ["billing_phone"] = Phone(b.To.Mobile),
                ["shipping_is_billing"] = true,
                ["order_items"] = items,
                ["payment_method"] = b.IsCod ? "COD" : "Prepaid",
                ["sub_total"] = b.IsCod ? b.CodAmount : b.DeclaredValue,
                ["length"] = b.LengthCm,
                ["breadth"] = b.BreadthCm,
                ["height"] = b.HeightCm,
                ["weight"] = Math.Round(b.WeightGrams / 1000m, 3),
            };

        var created = await SendAsync(HttpMethod.Post, isReturn ? "orders/create/return" : "orders/create/adhoc", order, cancellationToken);
        var orderId = created?["order_id"]?.ToString();
        var shipmentId = created?["shipment_id"]?.ToString()
                         ?? throw new BusinessException(Error.Failure("Shipping.ProviderError", "Shiprocket did not return a shipment."));

        var assign = new JsonObject { ["shipment_id"] = shipmentId };
        if (isReturn) assign["is_return"] = 1;
        var awbResponse = await SendAsync(HttpMethod.Post, "courier/assign/awb", assign, cancellationToken);
        var data = awbResponse?["response"]?["data"];
        var awb = data?["awb_code"]?.ToString();
        if (string.IsNullOrWhiteSpace(awb))
            throw new BusinessException(Error.Failure("Shipping.NoCourier", "No courier is available for this PIN code right now. Try again later or self-ship."));
        var courier = data?["courier_name"]?.ToString() ?? "Courier";

        string? labelUrl = null;
        DateTime? pickup = null;
        if (!isReturn)
        {
            var label = await SendAsync(HttpMethod.Post, "courier/generate/label", new JsonObject { ["shipment_id"] = new JsonArray(long.Parse(shipmentId, CultureInfo.InvariantCulture)) },
                cancellationToken);
            labelUrl = label?["label_url"]?.ToString();
        }
        try
        {
            var p = await SendAsync(HttpMethod.Post, "courier/generate/pickup", new JsonObject { ["shipment_id"] = new JsonArray(long.Parse(shipmentId, CultureInfo.InvariantCulture)) },
                cancellationToken);
            var date = p?["response"]?["pickup_scheduled_date"]?.ToString();
            if (!string.IsNullOrWhiteSpace(date)) pickup = ShiprocketFormat.ParseTime(date);
        }
        catch (BusinessException ex)
        {
            // Pickup can be requested again from the Shiprocket panel; the AWB and label are still valid.
            logger.LogWarning("Shiprocket pickup request for shipment {ShipmentId} failed: {Message}", shipmentId, ex.Error.Message);
        }

        int? courierId = int.TryParse(data?["courier_company_id"]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cid) ? cid : null;
        return new BookedShipment(orderId, shipmentId, awb, courier, $"https://shiprocket.co/tracking/{Uri.EscapeDataString(awb)}", labelUrl, null, pickup,
            courierId);
    }

    /// <summary>
    /// GET courier/serviceability/?pickup_postcode&amp;delivery_postcode&amp;weight (kg)&amp;cod (0/1)&amp;declared_value&amp;is_return (0/1).
    /// Response data.available_courier_companies[] has courier_company_id, courier_name, rate (total incl. COD charges),
    /// freight_charge, cod_charges and rto_charges. Picks the preferred courier (the booked one) when given, else
    /// Shiprocket's recommended courier, else the cheapest. Null when no courier serves the route.
    /// </summary>
    public async Task<ShippingRateQuote?> QuoteAsync(ShippingRateRequest r, CancellationToken cancellationToken)
    {
        var query = string.Create(CultureInfo.InvariantCulture,
            $"courier/serviceability/?pickup_postcode={Uri.EscapeDataString(r.PickupPincode)}&delivery_postcode={Uri.EscapeDataString(r.DeliveryPincode)}" +
            $"&weight={Math.Max(0.05m, Math.Round(r.WeightGrams / 1000m, 3))}&cod={(r.IsCod && !r.IsReturn ? 1 : 0)}" +
            $"&declared_value={Math.Round(r.DeclaredValue, 2)}&is_return={(r.IsReturn ? 1 : 0)}");
        var json = await SendAsync(HttpMethod.Get, query, null, cancellationToken);
        var data = json?["data"];
        var couriers = (data?["available_courier_companies"]?.AsArray() ?? [])
            .Where(c => c is not null && Num(c["rate"]) is > 0)
            .Select(c => c!)
            .ToList();
        if (couriers.Count == 0) return null;

        var recommended = Int(data?["recommended_courier_company_id"]) ?? Int(data?["shiprocket_recommended_courier_id"]);
        var pick = (r.PreferredCourierId is { } pid ? couriers.FirstOrDefault(c => Int(c["courier_company_id"]) == pid) : null)
                   ?? (r.PreferredCourierName is { Length: > 0 } name
                       ? couriers.FirstOrDefault(c => string.Equals(c["courier_name"]?.ToString(), name, StringComparison.OrdinalIgnoreCase))
                       : null)
                   ?? (recommended is { } rid ? couriers.FirstOrDefault(c => Int(c["courier_company_id"]) == rid) : null)
                   ?? couriers.OrderBy(c => Num(c["rate"])).First();

        var rate = Math.Round(Num(pick["rate"]) ?? 0m, 2, MidpointRounding.AwayFromZero);
        var rto = Num(pick["rto_charges"]);
        return new ShippingRateQuote(rate, rto is > 0 ? Math.Round(rto.Value, 2, MidpointRounding.AwayFromZero) : null,
            pick["courier_name"]?.ToString(), Int(pick["courier_company_id"]));
    }

    private static decimal? Num(JsonNode? node) =>
        decimal.TryParse(node?.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static int? Int(JsonNode? node) =>
        int.TryParse(node?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    public async Task CancelAsync(ShipmentRecord shipment, CancellationToken cancellationToken)
    {
        if (shipment.ProviderOrderId is null) return;
        await SendAsync(HttpMethod.Post, "orders/cancel",
            new JsonObject { ["ids"] = new JsonArray(long.Parse(shipment.ProviderOrderId, CultureInfo.InvariantCulture)) }, cancellationToken);
    }

    public async Task<IReadOnlyList<ProviderTrackingEvent>> TrackAsync(string awb, CancellationToken cancellationToken)
    {
        var json = await SendAsync(HttpMethod.Get, $"courier/track/awb/{Uri.EscapeDataString(awb)}", null, cancellationToken);
        var data = json?["tracking_data"];
        var events = new List<ProviderTrackingEvent>();
        foreach (var a in data?["shipment_track_activities"]?.AsArray() ?? [])
        {
            if (a is null) continue;
            var label = a["sr-status-label"]?.ToString();
            var activity = a["activity"]?.ToString();
            var date = a["date"]?.ToString();
            events.Add(new ProviderTrackingEvent(ShiprocketFormat.MapStatus(label) ?? ShiprocketFormat.MapStatus(activity), label ?? activity ?? "SCAN",
                a["location"]?.ToString(), activity, ShiprocketFormat.ParseTime(date), ShiprocketFormat.Key($"scan|{date}|{label}|{activity}")));
        }
        return events.OrderBy(e => e.At).ToList();
    }

    public bool VerifyWebhook(string? token) => SimulatedShippingProvider.TokenMatches(_options.WebhookToken, token);

    /// <summary>
    /// POST settings/company/addpickup { pickup_location (nickname, max 36), name, email, phone, address, address_2, city,
    /// state, country, pin_code }. Success returns pickup_id (or address.id). Shiprocket has no API to edit a pickup
    /// address, so a changed address is registered under a new nickname by the caller. When the nickname already exists
    /// (e.g. an earlier call timed out after Shiprocket saved it), GET settings/company/pickup finds it: same PIN code =
    /// adopted, else NicknameTaken. Shiprocket may ask to verify a new pickup address (phone OTP) in its panel before
    /// couriers are assigned from it.
    /// </summary>
    public async Task<PickupRegistration> RegisterPickupAsync(PickupLocationRequest r, CancellationToken cancellationToken)
    {
        if (!IsAvailable) return new PickupRegistration(SellerPickupStatus.Pending, null, "Shiprocket credentials are not configured.");

        var body = new JsonObject
        {
            ["pickup_location"] = r.Nickname,
            ["name"] = r.ContactName,
            ["email"] = r.Email,
            ["phone"] = Phone(r.Phone),
            ["address"] = r.Line1,
            ["address_2"] = r.Line2 ?? "",
            ["city"] = r.City,
            ["state"] = r.State,
            ["country"] = "India",
            ["pin_code"] = r.Pincode,
        };
        try
        {
            var (ok, status, json, text) = await SendRawAsync(HttpMethod.Post, "settings/company/addpickup", body, cancellationToken);
            if (ok && json?["success"]?.GetValueKind() is not JsonValueKind.False)
                return new PickupRegistration(SellerPickupStatus.Synced, Long(json?["pickup_id"]) ?? Long(json?["address"]?["id"]), null);

            var error = ErrorText(json, text, status);
            logger.LogWarning("Shiprocket addpickup {Nickname} failed with {Status}: {Error}", r.Nickname, status, error);
            if (error.Contains("already", StringComparison.OrdinalIgnoreCase) || error.Contains("in use", StringComparison.OrdinalIgnoreCase)
                || error.Contains("exist", StringComparison.OrdinalIgnoreCase))
            {
                var existing = await FindPickupAsync(r.Nickname, cancellationToken);
                if (existing is { } e)
                    return string.Equals(e.Pincode, r.Pincode, StringComparison.Ordinal)
                        ? new PickupRegistration(SellerPickupStatus.Synced, e.Id, null)
                        : new PickupRegistration(SellerPickupStatus.PendingRetry, null,
                            $"The pickup name {r.Nickname} is already registered in Shiprocket with another address.", NicknameTaken: true);
            }
            return new PickupRegistration(SellerPickupStatus.PendingRetry, null, error);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or BusinessException
                                       || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Shiprocket addpickup {Nickname} failed.", r.Nickname);
            return new PickupRegistration(SellerPickupStatus.PendingRetry, null,
                ex is BusinessException be ? be.Error.Message : "Could not reach Shiprocket: " + ex.Message);
        }
    }

    /// <summary>GET settings/company/pickup: data.shipping_address[] { id, pickup_location, pin_code }.</summary>
    private async Task<(long? Id, string? Pincode)?> FindPickupAsync(string nickname, CancellationToken cancellationToken)
    {
        var (ok, _, json, _) = await SendRawAsync(HttpMethod.Get, "settings/company/pickup", null, cancellationToken);
        if (!ok) return null;
        foreach (var a in json?["data"]?["shipping_address"]?.AsArray() ?? [])
            if (a is not null && string.Equals(a["pickup_location"]?.ToString(), nickname, StringComparison.OrdinalIgnoreCase))
                return (Long(a["id"]), a["pin_code"]?.ToString()?.Trim());
        return null;
    }

    /// <summary>Like SendAsync but returns non-success responses instead of throwing (pickup registration reads the errors).</summary>
    private async Task<(bool Ok, int Status, JsonNode? Json, string Text)> SendRawAsync(HttpMethod method, string path, JsonNode? body,
        CancellationToken cancellationToken)
    {
        var token = await GetTokenAsync(cancellationToken);
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);

        using var response = await http.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) _token = null;
        JsonNode? json = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(text)) json = JsonNode.Parse(text);
        }
        catch (JsonException)
        {
        }
        return (response.IsSuccessStatusCode, (int)response.StatusCode, json, text);
    }

    /// <summary>Shiprocket errors: { message, errors: { field: [ "text" ] } }.</summary>
    private static string ErrorText(JsonNode? json, string text, int status)
    {
        var parts = new List<string>();
        if (json?["message"]?.ToString() is { Length: > 0 } m) parts.Add(m);
        if (json?["errors"] is JsonObject errors)
            foreach (var (_, value) in errors)
                if (value is JsonArray list) parts.AddRange(list.Select(v => v?.ToString()).OfType<string>());
                else if (value?.ToString() is { Length: > 0 } v) parts.Add(v);
        var message = parts.Count > 0 ? string.Join(" ", parts.Distinct()) : (text.Length > 200 ? text[..200] : text);
        return $"Shiprocket ({status}): {message}";
    }

    private static long? Long(JsonNode? node) =>
        long.TryParse(node?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    private async Task<JsonNode?> SendAsync(HttpMethod method, string path, JsonNode? body, CancellationToken cancellationToken)
    {
        if (!IsAvailable)
            throw new BusinessException(Error.Validation("Shipping.NotConfigured", "Courier booking is not set up. Choose self-ship."));

        var token = await GetTokenAsync(cancellationToken);
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);

        using var response = await http.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) _token = null;
            logger.LogError("Shiprocket {Method} {Path} failed with {Status}: {Body}", method, path, (int)response.StatusCode, text);
            string? message = null;
            try
            {
                message = JsonNode.Parse(text)?["message"]?.ToString();
            }
            catch (JsonException)
            {
            }
            throw new BusinessException(Error.Failure("Shipping.ProviderError",
                "The courier service rejected the request" + (string.IsNullOrWhiteSpace(message) ? "." : ": " + message)));
        }
        return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
    }

    private async Task<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        if (_token is not null && _tokenExpiresAt > DateTime.UtcNow) return _token;
        await TokenLock.WaitAsync(cancellationToken);
        try
        {
            if (_token is not null && _tokenExpiresAt > DateTime.UtcNow) return _token;
            using var response = await http.PostAsJsonAsync("auth/login", new { email = _options.Email, password = _options.Password }, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogError("Shiprocket login failed with {Status}.", (int)response.StatusCode);
                throw new BusinessException(Error.Failure("Shipping.ProviderError", "Could not sign in to the courier service."));
            }
            var json = await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken);
            _token = json?["token"]?.ToString() ?? throw new BusinessException(Error.Failure("Shipping.ProviderError", "Could not sign in to the courier service."));
            _tokenExpiresAt = DateTime.UtcNow.AddDays(9);
            return _token;
        }
        finally
        {
            TokenLock.Release();
        }
    }

    private static string Ist(DateTime utc) => utc.AddMinutes(330).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Shiprocket wants the 10-digit number without +91.</summary>
    private static string Phone(string mobile)
    {
        var digits = new string((mobile ?? string.Empty).Where(char.IsDigit).ToArray());
        return digits.Length > 10 ? digits[^10..] : digits;
    }
}

using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.Models.Common;
using Viento.Models.Payments;

namespace Viento.Services.Commerce;

/// <summary>A verified webhook event, in gateway-neutral form.</summary>
internal sealed record GatewayWebhookEvent(string EventId, string EventType, GatewayPayment? Payment, string? GatewayOrderId,
    GatewayRefund? Refund = null);

/// <summary>A refund as reported by the gateway. Status: processed, pending or failed.</summary>
internal sealed record GatewayRefund(string RefundId, string PaymentId, long AmountPaise, string Status, string? Receipt);

/// <summary>
/// An online payment gateway. Razorpay in test/live mode, or the simulated gateway for development (no keys needed).
/// Both use Razorpay's webhook format and signature (HMAC-SHA256 of the raw body), so the same webhook code is tested.
/// </summary>
internal interface IPaymentGateway
{
    /// <summary>"razorpay" or "simulated" (stored on the intent and used in the webhook URL).</summary>
    string Name { get; }

    /// <summary>Public key the browser needs (Razorpay key id). Null for the simulated gateway.</summary>
    string? PublicKeyId { get; }

    Task<string> CreateOrderAsync(long amountPaise, string currency, string receipt, IReadOnlyDictionary<string, string> notes,
        CancellationToken cancellationToken);

    /// <summary>Server-side status check: every payment attempt on the gateway order.</summary>
    Task<IReadOnlyList<GatewayPayment>> GetOrderPaymentsAsync(string gatewayOrderId, CancellationToken cancellationToken);

    /// <summary>Captures an authorized payment (when the account does not capture automatically).</summary>
    Task<GatewayPayment> CaptureAsync(string paymentId, long amountPaise, string currency, CancellationToken cancellationToken);

    bool VerifyWebhookSignature(string rawBody, string? signature);

    /// <summary>
    /// Refunds part or all of a captured payment back to the buyer's original method. <paramref name="receipt"/> (our
    /// refund number) makes a retry safe: if a refund with that receipt already exists on the payment, it is returned.
    /// </summary>
    Task<GatewayRefund> RefundAsync(string paymentId, long amountPaise, string receipt, CancellationToken cancellationToken);

    Task<GatewayRefund?> GetRefundAsync(string paymentId, string refundId, CancellationToken cancellationToken);
}

/// <summary>Razorpay webhook/payment JSON helpers, shared by both gateways.</summary>
internal static class RazorpayFormat
{
    public static string Hmac(string secret, string message) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(message)));

    public static bool SignatureMatches(string secret, string rawBody, string? signature)
    {
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(signature)) return false;
        var expected = Encoding.ASCII.GetBytes(Hmac(secret, rawBody));
        var given = Encoding.ASCII.GetBytes(signature.Trim().ToLowerInvariant());
        return CryptographicOperations.FixedTimeEquals(expected, given);
    }

    public static GatewayRefund? ReadRefund(JsonNode? entity)
    {
        var id = entity?["id"]?.GetValue<string>();
        var paymentId = entity?["payment_id"]?.GetValue<string>();
        if (id is null || paymentId is null) return null;
        return new GatewayRefund(id, paymentId, entity?["amount"]?.GetValue<long>() ?? 0, entity?["status"]?.GetValue<string>() ?? "pending",
            entity?["receipt"]?.GetValue<string>());
    }

    public static GatewayPayment? ReadPayment(JsonNode? entity)
    {
        if (entity is null) return null;
        var status = entity["status"]?.GetValue<string>() switch
        {
            "captured" => PaymentTransactionStatus.Captured,
            "authorized" => PaymentTransactionStatus.Authorized,
            "failed" => PaymentTransactionStatus.Failed,
            _ => (PaymentTransactionStatus?)null,
        };
        var id = entity["id"]?.GetValue<string>();
        var orderId = entity["order_id"]?.GetValue<string>();
        if (status is null || id is null || orderId is null) return null;

        return new GatewayPayment(
            id,
            orderId,
            entity["amount"]?.GetValue<long>() ?? 0,
            entity["currency"]?.GetValue<string>() ?? "INR",
            status.Value,
            entity["method"]?.GetValue<string>(),
            entity["error_code"]?.GetValue<string>(),
            entity["error_description"]?.GetValue<string>(),
            entity.ToJsonString());
    }

    /// <summary>Parses a webhook body: payment.captured, payment.authorized, payment.failed, order.paid.</summary>
    public static GatewayWebhookEvent? ParseWebhook(string rawBody, string? eventIdHeader)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(rawBody);
        }
        catch (JsonException)
        {
            return null;
        }

        var type = root?["event"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(type)) return null;

        var payment = ReadPayment(root?["payload"]?["payment"]?["entity"]);
        var refund = ReadRefund(root?["payload"]?["refund"]?["entity"]);
        var orderId = root?["payload"]?["order"]?["entity"]?["id"]?.GetValue<string>() ?? payment?.GatewayOrderId;

        // Razorpay sends the event id in the X-Razorpay-Event-Id header; fall back to a hash of the body.
        var eventId = !string.IsNullOrWhiteSpace(eventIdHeader)
            ? eventIdHeader.Trim()
            : "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawBody)));
        if (eventId.Length > 100) eventId = eventId[..100];

        return new GatewayWebhookEvent(eventId, type, payment, orderId, refund);
    }

    /// <summary>A webhook body in Razorpay's format (used by the simulated gateway).</summary>
    public static string BuildWebhook(string eventType, GatewayPayment payment)
    {
        var entity = new JsonObject
        {
            ["id"] = payment.PaymentId,
            ["entity"] = "payment",
            ["amount"] = payment.AmountPaise,
            ["currency"] = payment.Currency,
            ["status"] = payment.Status switch
            {
                PaymentTransactionStatus.Captured => "captured",
                PaymentTransactionStatus.Authorized => "authorized",
                _ => "failed",
            },
            ["order_id"] = payment.GatewayOrderId,
            ["method"] = payment.Method,
            ["captured"] = payment.Status == PaymentTransactionStatus.Captured,
            ["error_code"] = payment.ErrorCode,
            ["error_description"] = payment.ErrorDescription,
            ["created_at"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        };
        var root = new JsonObject
        {
            ["entity"] = "event",
            ["account_id"] = "acc_simulated",
            ["event"] = eventType,
            ["contains"] = new JsonArray("payment"),
            ["payload"] = new JsonObject { ["payment"] = new JsonObject { ["entity"] = entity } },
            ["created_at"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        };
        return root.ToJsonString();
    }
}

/// <summary>Razorpay Orders + Payments API (https://razorpay.com/docs/api/). Uses basic auth with the key id and secret.</summary>
internal sealed class RazorpayGateway(HttpClient http, IOptions<PaymentOptions> options, ILogger<RazorpayGateway> logger) : IPaymentGateway
{
    private readonly RazorpayOptions _options = options.Value.Razorpay;

    public string Name => "razorpay";
    public string? PublicKeyId => _options.KeyId;

    public async Task<string> CreateOrderAsync(long amountPaise, string currency, string receipt, IReadOnlyDictionary<string, string> notes,
        CancellationToken cancellationToken)
    {
        var body = new { amount = amountPaise, currency, receipt = receipt.Length > 40 ? receipt[..40] : receipt, notes };
        using var response = await SendAsync(HttpMethod.Post, "orders", body, cancellationToken);
        var json = await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken);
        return json?["id"]?.GetValue<string>() ?? throw new InvalidOperationException("Razorpay did not return an order id.");
    }

    public async Task<IReadOnlyList<GatewayPayment>> GetOrderPaymentsAsync(string gatewayOrderId, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, $"orders/{Uri.EscapeDataString(gatewayOrderId)}/payments", null, cancellationToken);
        var json = await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken);
        return (json?["items"]?.AsArray() ?? []).Select(RazorpayFormat.ReadPayment).OfType<GatewayPayment>().ToList();
    }

    public async Task<GatewayPayment> CaptureAsync(string paymentId, long amountPaise, string currency, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Post, $"payments/{Uri.EscapeDataString(paymentId)}/capture",
            new { amount = amountPaise, currency }, cancellationToken);
        var json = await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken);
        return RazorpayFormat.ReadPayment(json) ?? throw new InvalidOperationException("Razorpay returned an unexpected capture response.");
    }

    public bool VerifyWebhookSignature(string rawBody, string? signature) =>
        RazorpayFormat.SignatureMatches(_options.WebhookSecret, rawBody, signature);

    public async Task<GatewayRefund> RefundAsync(string paymentId, long amountPaise, string receipt, CancellationToken cancellationToken)
    {
        // A retry after a lost response must not refund twice: look for a refund with our receipt first.
        using (var existing = await SendAsync(HttpMethod.Get, $"payments/{Uri.EscapeDataString(paymentId)}/refunds?count=100", null, cancellationToken))
        {
            var list = await existing.Content.ReadFromJsonAsync<JsonNode>(cancellationToken);
            var match = (list?["items"]?.AsArray() ?? []).Select(RazorpayFormat.ReadRefund)
                .FirstOrDefault(r => r is not null && string.Equals(r.Receipt, receipt, StringComparison.Ordinal));
            if (match is not null) return match;
        }

        using var response = await SendAsync(HttpMethod.Post, $"payments/{Uri.EscapeDataString(paymentId)}/refund",
            new { amount = amountPaise, speed = "normal", receipt, notes = new { refund = receipt } }, cancellationToken);
        var json = await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken);
        return RazorpayFormat.ReadRefund(json) ?? throw new InvalidOperationException("Razorpay returned an unexpected refund response.");
    }

    public async Task<GatewayRefund?> GetRefundAsync(string paymentId, string refundId, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, $"payments/{Uri.EscapeDataString(paymentId)}/refunds/{Uri.EscapeDataString(refundId)}",
            null, cancellationToken);
        return RazorpayFormat.ReadRefund(await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken));
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.KeyId) || string.IsNullOrWhiteSpace(_options.KeySecret))
            throw new BusinessException(Error.Failure("Payments.NotConfigured", "Online payment is not set up yet. Please choose cash on delivery."));

        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.ASCII.GetBytes($"{_options.KeyId}:{_options.KeySecret}")));
        if (body is not null) request.Content = JsonContent.Create(body);

        var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            logger.LogError("Razorpay {Method} {Path} failed with {Status}: {Body}", method, path, (int)response.StatusCode, text);
            response.Dispose();
            throw new BusinessException(Error.Failure("Payments.GatewayError", "The payment gateway could not be reached. Please try again."));
        }
        return response;
    }
}

/// <summary>
/// Development gateway: no keys, no money. Orders and payments live in memory (lost on restart). A payment is completed
/// with POST payments/simulated/{intentId}/complete, which sends a correctly signed Razorpay-style webhook to the
/// webhook endpoint, so the real webhook path (signature, idempotency, order placement) is exercised.
/// </summary>
internal sealed class SimulatedGateway(IOptions<PaymentOptions> options) : IPaymentGateway
{
    private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, GatewayPayment>> Orders = new();

    private readonly SimulatedGatewayOptions _options = options.Value.Simulated;

    public string Name => "simulated";
    public string? PublicKeyId => null;
    public string WebhookSecret => _options.WebhookSecret;

    public Task<string> CreateOrderAsync(long amountPaise, string currency, string receipt, IReadOnlyDictionary<string, string> notes,
        CancellationToken cancellationToken)
    {
        var id = "order_sim_" + Guid.NewGuid().ToString("N")[..14];
        Orders[id] = new ConcurrentDictionary<string, GatewayPayment>();
        return Task.FromResult(id);
    }

    public Task<IReadOnlyList<GatewayPayment>> GetOrderPaymentsAsync(string gatewayOrderId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<GatewayPayment>>(Orders.TryGetValue(gatewayOrderId, out var payments) ? payments.Values.ToList() : []);

    public Task<GatewayPayment> CaptureAsync(string paymentId, long amountPaise, string currency, CancellationToken cancellationToken)
    {
        foreach (var payments in Orders.Values)
            if (payments.TryGetValue(paymentId, out var p))
            {
                var captured = p with { Status = PaymentTransactionStatus.Captured };
                payments[paymentId] = captured;
                return Task.FromResult(captured);
            }
        throw new InvalidOperationException("Unknown simulated payment.");
    }

    public bool VerifyWebhookSignature(string rawBody, string? signature) =>
        RazorpayFormat.SignatureMatches(_options.WebhookSecret, rawBody, signature);

    private static readonly ConcurrentDictionary<string, GatewayRefund> Refunds = new();

    /// <summary>Simulated refunds are processed at once (no money moves). The same receipt always returns the same refund.</summary>
    public Task<GatewayRefund> RefundAsync(string paymentId, long amountPaise, string receipt, CancellationToken cancellationToken) =>
        Task.FromResult(Refunds.GetOrAdd(receipt, _ => new GatewayRefund("rfnd_sim_" + Guid.NewGuid().ToString("N")[..14], paymentId, amountPaise,
            "processed", receipt)));

    public Task<GatewayRefund?> GetRefundAsync(string paymentId, string refundId, CancellationToken cancellationToken) =>
        Task.FromResult(Refunds.Values.FirstOrDefault(r => r.RefundId == refundId));

    /// <summary>Records a simulated payment attempt on the order and returns it.</summary>
    public GatewayPayment Pay(string gatewayOrderId, long amountPaise, string currency, bool success, string method)
    {
        var payment = new GatewayPayment(
            "pay_sim_" + Guid.NewGuid().ToString("N")[..14],
            gatewayOrderId,
            amountPaise,
            currency,
            success ? PaymentTransactionStatus.Captured : PaymentTransactionStatus.Failed,
            method,
            success ? null : "BAD_REQUEST_ERROR",
            success ? null : "Payment failed (simulated). The bank declined the transaction.",
            null);
        Orders.GetOrAdd(gatewayOrderId, _ => new ConcurrentDictionary<string, GatewayPayment>())[payment.PaymentId] = payment;
        return payment;
    }
}

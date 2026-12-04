using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Viento.DataAccess.IRepositories.Commerce;
using Viento.Models.Common;
using Viento.Models.Ordering;
using Viento.Models.Payments;

namespace Viento.Services.Commerce;

/// <summary>
/// Online payment confirmation. An order is placed only when the gateway confirms the payment:
/// - the gateway's webhook (signature checked; a replayed event is recognised by its id and ignored), or
/// - a server-side status check with the gateway (when the buyer's page asks for the status, and every few minutes from
///   the reconciliation job), in case the webhook is late or lost.
/// The browser's "payment success" callback is never trusted; it only shows the waiting screen.
/// </summary>
public interface IPaymentService
{
    Task<Result<PaymentStatusResponse>> GetStatusAsync(long userId, Guid intentId, CancellationToken cancellationToken = default);

    /// <summary>Returns a short result for the log; Unauthorized when the signature is wrong.</summary>
    Task<Result<string>> HandleWebhookAsync(string gatewayName, string rawBody, string? signature, string? eventId,
        CancellationToken cancellationToken = default);

    /// <summary>Development: completes a payment on the simulated gateway (sends a signed webhook unless told not to).</summary>
    Task<Result<PaymentStatusResponse>> SimulateAsync(long userId, Guid intentId, SimulatedPaymentRequest request, CancellationToken cancellationToken = default);

    /// <summary>Background job: checks pending payments with the gateway. Returns how many orders were placed.</summary>
    Task<int> ReconcileAsync(CancellationToken cancellationToken = default);
}

internal sealed class PaymentService(
    IPaymentRepository payments,
    IOrderRepository orders,
    IPaymentGateway gateway,
    IOrderPlacer placer,
    IMemoryCache cache,
    Fulfilment.IRefundCreator refunds,
    Microsoft.Extensions.Options.IOptions<PaymentOptions> options,
    ILogger<PaymentService> logger) : IPaymentService
{
    private readonly PaymentOptions _options = options.Value;

    private static readonly Error IntentNotFound = Error.NotFound("Payments.IntentNotFound", "Payment not found.");

    public async Task<Result<PaymentStatusResponse>> GetStatusAsync(long userId, Guid intentId, CancellationToken cancellationToken = default)
    {
        var data = await payments.GetAsync(intentId, null, null, null, userId, cancellationToken);
        if (data is null) return IntentNotFound;

        // Fallback: ask the gateway directly (at most every 5 seconds per payment).
        if (data.Intent.Status == PaymentIntentStatus.Created && data.Intent.GatewayOrderId is not null
            && cache.TryGetValue($"payments.checked.{intentId}", out _) == false)
        {
            cache.Set($"payments.checked.{intentId}", true, TimeSpan.FromSeconds(5));
            await SyncWithGatewayAsync(data.Intent, cancellationToken);
            data = await payments.GetAsync(intentId, null, null, null, userId, cancellationToken) ?? data;
        }

        return await ToStatusAsync(data, cancellationToken);
    }

    public async Task<Result<string>> HandleWebhookAsync(string gatewayName, string rawBody, string? signature, string? eventId,
        CancellationToken cancellationToken = default)
    {
        if (!string.Equals(gatewayName, gateway.Name, StringComparison.OrdinalIgnoreCase))
            return Error.NotFound("Payments.UnknownGateway", "Unknown payment gateway.");

        // Invalid signatures are not stored, so a forged request cannot "use up" a real event id.
        if (!gateway.VerifyWebhookSignature(rawBody, signature))
        {
            logger.LogWarning("Rejected {Gateway} webhook with an invalid signature.", gatewayName);
            return Error.Unauthorized("Payments.InvalidSignature", "Invalid webhook signature.");
        }

        var e = RazorpayFormat.ParseWebhook(rawBody, eventId);
        if (e is null) return Error.Validation("Payments.InvalidWebhook", "The webhook body could not be read.");

        var record = await payments.RecordWebhookAsync(gateway.Name, e.EventId, e.EventType, rawBody, cancellationToken);
        if (!record.ShouldProcess)
        {
            logger.LogInformation("Webhook {EventId} ({Type}) was already processed; replay ignored.", e.EventId, e.EventType);
            return "duplicate: already processed";
        }

        var result = await ProcessEventAsync(e, cancellationToken);
        await payments.MarkWebhookProcessedAsync(record.Id, result, cancellationToken);
        logger.LogInformation("Webhook {EventId} ({Type}): {Result}", e.EventId, e.EventType, result);
        return result;
    }

    public async Task<Result<PaymentStatusResponse>> SimulateAsync(long userId, Guid intentId, SimulatedPaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        if (gateway is not SimulatedGateway simulated)
            return Error.Validation("Payments.NotSimulated", "The simulated gateway is not enabled (Payments:Gateway).");

        var data = await payments.GetAsync(intentId, null, null, null, userId, cancellationToken);
        if (data is null) return IntentNotFound;
        var intent = data.Intent;
        if (intent.GatewayOrderId is null) return Error.Conflict("Payments.NotStarted", "This payment has not been started.");

        // Replay test: with an eventId and an already captured payment, resend that payment's webhook (it must be ignored).
        GatewayPayment payment;
        var captured = data.Transactions.FirstOrDefault(t => t.Status == PaymentTransactionStatus.Captured);
        if (!string.IsNullOrWhiteSpace(request.EventId) && captured is not null)
        {
            var last = captured;
            payment = new GatewayPayment(last.GatewayPaymentId, intent.GatewayOrderId, CheckoutService.ToPaise(last.Amount), intent.CurrencyCode,
                last.Status, last.Method, last.ErrorCode, last.ErrorDescription, null);
        }
        else
        {
            if (intent.Status != PaymentIntentStatus.Created)
                return Error.Conflict("Payments.IntentClosed", "This payment is already complete.");
            var method = request.Method?.Trim().ToLowerInvariant() is "upi" or "card" or "netbanking" or "wallet" ? request.Method.Trim().ToLowerInvariant() : "upi";
            payment = simulated.Pay(intent.GatewayOrderId, CheckoutService.ToPaise(intent.Amount), intent.CurrencyCode, request.Success, method);
        }

        if (request.SendWebhook)
        {
            var body = RazorpayFormat.BuildWebhook(payment.Status == PaymentTransactionStatus.Failed ? "payment.failed" : "payment.captured", payment);
            var signature = RazorpayFormat.Hmac(simulated.WebhookSecret, body);
            var eventId = string.IsNullOrWhiteSpace(request.EventId) ? "evt_sim_" + Guid.NewGuid().ToString("N")[..14] : request.EventId.Trim();
            var handled = await HandleWebhookAsync(simulated.Name, body, signature, eventId, cancellationToken);
            logger.LogInformation("Simulated webhook {EventId}: {Result}", eventId, handled.IsSuccess ? handled.Value : handled.Error.Message);
        }

        var after = await payments.GetAsync(intentId, null, null, null, userId, cancellationToken) ?? data;
        return await ToStatusAsync(after, cancellationToken);
    }

    public async Task<int> ReconcileAsync(CancellationToken cancellationToken = default)
    {
        var pending = await payments.ListPendingAsync(_options.ReconcileAfterSeconds, _options.ReconcileMaxAgeHours, 50, cancellationToken);
        var placed = 0;
        foreach (var intent in pending.Where(i => string.Equals(i.Gateway, gateway.Name, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                if (await SyncWithGatewayAsync(intent, cancellationToken)) placed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Reconciliation of payment {IntentId} failed; will retry.", intent.IntentId);
            }
        }
        return placed;
    }

    // ---------------------------------------------------------------- Internals

    private async Task<string> ProcessEventAsync(GatewayWebhookEvent e, CancellationToken cancellationToken)
    {
        if (e.EventType.StartsWith("refund.", StringComparison.Ordinal))
            return e.Refund is null ? $"ignored: {e.EventType} has no refund" : await refunds.HandleGatewayRefundAsync(e.Refund, cancellationToken);

        if (e.GatewayOrderId is null) return $"ignored: {e.EventType} has no order id";

        var data = await payments.GetAsync(null, gateway.Name, e.GatewayOrderId, null, null, cancellationToken);
        if (data is null) return $"ignored: unknown gateway order {e.GatewayOrderId}";

        switch (e.EventType)
        {
            case "payment.captured" or "order.paid" when e.Payment is not null:
                return await ConfirmAsync(data.Intent, e.Payment with { Status = PaymentTransactionStatus.Captured }, cancellationToken);

            case "payment.authorized" when e.Payment is not null:
                // Accounts without auto-capture: capture now, then confirm.
                await payments.RecordTransactionAsync(data.Intent.Id, e.Payment, cancellationToken);
                var captured = await gateway.CaptureAsync(e.Payment.PaymentId, e.Payment.AmountPaise, e.Payment.Currency, cancellationToken);
                return await ConfirmAsync(data.Intent, captured, cancellationToken);

            case "payment.failed" when e.Payment is not null:
                await payments.RecordTransactionAsync(data.Intent.Id, e.Payment, cancellationToken);
                return $"payment {e.Payment.PaymentId} failed: {e.Payment.ErrorDescription}";

            default:
                return $"ignored: {e.EventType}";
        }
    }

    /// <summary>Checks the gateway for a captured (or authorized) payment on the intent's order. True when an order was placed.</summary>
    private async Task<bool> SyncWithGatewayAsync(PaymentIntentRecord intent, CancellationToken cancellationToken)
    {
        if (intent.GatewayOrderId is null) return false;
        var attempts = await gateway.GetOrderPaymentsAsync(intent.GatewayOrderId, cancellationToken);

        var captured = attempts.FirstOrDefault(p => p.Status == PaymentTransactionStatus.Captured);
        if (captured is null)
        {
            var authorized = attempts.FirstOrDefault(p => p.Status == PaymentTransactionStatus.Authorized);
            if (authorized is not null)
                captured = await gateway.CaptureAsync(authorized.PaymentId, authorized.AmountPaise, authorized.Currency, cancellationToken);
        }

        foreach (var failed in attempts.Where(p => p.Status == PaymentTransactionStatus.Failed))
            await payments.RecordTransactionAsync(intent.Id, failed, cancellationToken);

        if (captured is null) return false;
        var result = await ConfirmAsync(intent, captured, cancellationToken);
        logger.LogInformation("Payment {IntentId} confirmed by status check: {Result}", intent.IntentId, result);
        return result.StartsWith("order", StringComparison.Ordinal);
    }

    /// <summary>A captured payment: check the amount, then place the order (idempotent). Never throws for business errors.</summary>
    private async Task<string> ConfirmAsync(PaymentIntentRecord intent, GatewayPayment payment, CancellationToken cancellationToken)
    {
        await payments.RecordTransactionAsync(intent.Id, payment, cancellationToken);

        var expected = CheckoutService.ToPaise(intent.Amount);
        if (payment.AmountPaise != expected || !string.Equals(payment.Currency, intent.CurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            var message = $"Amount mismatch: expected {expected} {intent.CurrencyCode} paise, received {payment.AmountPaise} {payment.Currency}.";
            logger.LogError("Payment {IntentId}: {Message} Refund needed.", intent.IntentId, message);
            await payments.CompleteAsync(intent.Id, PaymentIntentStatus.PaidNotPlaced, null, message, cancellationToken);
            return "paidNotPlaced: " + message;
        }

        var session = await orders.GetSessionAsync(intent.CheckoutSessionId, intent.UserId, cancellationToken);
        if (session is null) return "ignored: checkout session not found";

        try
        {
            var order = await placer.PlaceAsync(session, PaymentMethod.Online, intent, cancellationToken);
            return order.IsNew ? $"order {order.OrderNumber} placed" : $"order {order.OrderNumber} already placed";
        }
        catch (BusinessException ex)
        {
            // Paid, but the order cannot be placed (e.g. stock ran out after the reservation expired): flag for a refund.
            logger.LogError("Payment {IntentId} captured but the order could not be placed: {Code} {Message}. Refund needed.",
                intent.IntentId, ex.Error.Code, ex.Error.Message);
            await payments.CompleteAsync(intent.Id, PaymentIntentStatus.PaidNotPlaced, null, ex.Error.Message, cancellationToken);
            return $"paidNotPlaced: {ex.Error.Code}";
        }
    }

    private async Task<PaymentStatusResponse> ToStatusAsync(PaymentIntentData data, CancellationToken cancellationToken)
    {
        var i = data.Intent;
        string? orderNumber = null;
        if (i.OrderId is not null)
            orderNumber = (await orders.GetSessionAsync(i.CheckoutSessionId, i.UserId, cancellationToken))?.OrderNumber;

        var lastFailure = data.Transactions.FirstOrDefault(t => t.Status == PaymentTransactionStatus.Failed);
        return new PaymentStatusResponse
        {
            IntentId = i.IntentId,
            Status = i.Status switch
            {
                PaymentIntentStatus.Paid => "paid",
                PaymentIntentStatus.Failed => "failed",
                PaymentIntentStatus.Expired => "expired",
                PaymentIntentStatus.PaidNotPlaced => "paidNotPlaced",
                _ => "pending",
            },
            OrderNumber = orderNumber,
            Message = i.Status switch
            {
                PaymentIntentStatus.PaidNotPlaced =>
                    "Your payment was received but we could not place the order (an item sold out). The amount will be refunded in 5-7 working days.",
                PaymentIntentStatus.Expired => "This payment window has closed. Please start checkout again.",
                PaymentIntentStatus.Created when lastFailure is not null => lastFailure.ErrorDescription ?? "The last payment attempt failed.",
                _ => null,
            },
        };
    }
}

namespace Viento.Models.Payments;

/// <summary>Values match payments.PaymentIntents.Status.</summary>
public enum PaymentIntentStatus : byte
{
    Created = 1,
    Paid = 2,
    Failed = 3,
    Expired = 4,
    PaidNotPlaced = 5,
}

/// <summary>Values match payments.PaymentTransactions.Status.</summary>
public enum PaymentTransactionStatus : byte
{
    Authorized = 1,
    Captured = 2,
    Failed = 3,
}

/// <summary>payments.usp_PaymentIntent_Get / _Create row.</summary>
public sealed class PaymentIntentRecord
{
    public long Id { get; init; }
    public Guid IntentId { get; init; }
    public Guid CheckoutSessionId { get; init; }
    public long UserId { get; init; }
    public long? OrderId { get; init; }
    public string Gateway { get; init; } = string.Empty;
    public string? GatewayOrderId { get; init; }
    public decimal Amount { get; init; }
    public string CurrencyCode { get; init; } = "INR";
    public PaymentIntentStatus Status { get; init; }
    public string? LastError { get; init; }
    public DateTime? PaidAt { get; init; }
    public DateTime CreatedAt { get; init; }
}

/// <summary>payments.usp_PaymentIntent_Get result 2.</summary>
public sealed class PaymentTransactionRecord
{
    public string GatewayPaymentId { get; init; } = string.Empty;
    public string? Method { get; init; }
    public decimal Amount { get; init; }
    public PaymentTransactionStatus Status { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorDescription { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}

public sealed record PaymentIntentData(PaymentIntentRecord Intent, IReadOnlyList<PaymentTransactionRecord> Transactions);

/// <summary>payments.usp_Webhook_Record.</summary>
public sealed class WebhookRecordResult
{
    public long Id { get; init; }
    public bool ShouldProcess { get; init; }
}

/// <summary>A payment attempt as reported by the gateway.</summary>
public sealed record GatewayPayment(
    string PaymentId,
    string GatewayOrderId,
    long AmountPaise,
    string Currency,
    PaymentTransactionStatus Status,
    string? Method,
    string? ErrorCode,
    string? ErrorDescription,
    string? RawJson);

/// <summary>GET payments/{intentId}/status.</summary>
public sealed class PaymentStatusResponse
{
    public Guid IntentId { get; init; }

    /// <summary>pending, paid, failed, expired, paidNotPlaced.</summary>
    public string Status { get; init; } = string.Empty;

    public string? OrderNumber { get; init; }

    /// <summary>The last failed attempt's reason, while the buyer can still retry.</summary>
    public string? Message { get; init; }
}

/// <summary>Development only: complete a simulated payment.</summary>
public sealed class SimulatedPaymentRequest
{
    /// <summary>true = payment succeeds, false = payment fails.</summary>
    public bool Success { get; init; } = true;

    /// <summary>upi, card, netbanking or wallet.</summary>
    public string Method { get; init; } = "upi";

    /// <summary>false = do not send the webhook (tests the status-check fallback and the reconciliation job).</summary>
    public bool SendWebhook { get; init; } = true;

    /// <summary>
    /// Webhook event id to use. Call once with an id (payment captured, order placed), then again with the same id: the
    /// captured payment's webhook is sent again and must be ignored as a replay.
    /// </summary>
    public string? EventId { get; init; }
}

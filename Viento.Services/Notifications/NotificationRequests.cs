using System.Text.Json;
using Viento.DataAccess.IRepositories;
using Viento.Models.Notifications;
using Viento.Models.Outbox;

namespace Viento.Services.Notifications;

/// <summary>Who receives a notification. In-app messages need <see cref="UserId"/>; SMS needs a mobile; email needs an address.</summary>
public sealed record NotificationRecipient(long? UserId, string? MobileE164, string? Email, string? Name = null);

/// <summary>
/// One templated notification ("Notifications.Send" outbox message). The template set for <see cref="TemplateCode"/>
/// (one row per channel in notifications.NotificationTemplates) decides which channels are used and the text.
/// <see cref="Data"/> fills the {{placeholders}}; {{name}} (recipient name, or "there") and {{link}} (absolute URL of
/// <see cref="Link"/>) are always available. <see cref="Link"/> is a site-relative path such as "/orders/VN2612010001".
/// <see cref="Channels"/> limits the channels used (null = every channel of the template set).
/// </summary>
public sealed record NotificationRequest(
    string TemplateCode,
    NotificationRecipient To,
    IReadOnlyDictionary<string, string?> Data,
    string? Link = null,
    IReadOnlyList<NotificationChannel>? Channels = null);

public static class NotificationOutbox
{
    public const string MessageType = "Notifications.Send";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Queues a templated notification. Call it inside the same unit of work as the business change, so the message
    /// exists only if the change commits. Does nothing when the recipient has no user id, mobile or email.
    /// </summary>
    public static Task EnqueueNotificationAsync(this IOutboxRepository outbox, NotificationRequest request, CancellationToken cancellationToken) =>
        request.To.UserId is null && string.IsNullOrWhiteSpace(request.To.MobileE164) && string.IsNullOrWhiteSpace(request.To.Email)
            ? Task.CompletedTask
            : outbox.EnqueueAsync(MessageType, JsonSerializer.Serialize(request, Json), cancellationToken);

    /// <summary>Shorthand: <c>outbox.NotifyAsync(TemplateCodes.OrderShipped, to, ct, ("orderNumber", no), ("awb", awb))</c>.</summary>
    public static Task NotifyAsync(this IOutboxRepository outbox, string templateCode, NotificationRecipient to, string? link,
        CancellationToken cancellationToken, params (string Key, string? Value)[] data) =>
        outbox.EnqueueNotificationAsync(
            new NotificationRequest(templateCode, to, data.ToDictionary(d => d.Key, d => d.Value, StringComparer.OrdinalIgnoreCase), link),
            cancellationToken);

    public static NotificationRequest? Read(OutboxMessage message) => JsonSerializer.Deserialize<NotificationRequest>(message.Payload, Json);
}

/// <summary>
/// Template codes. Each must have rows in notifications.NotificationTemplates (seeded by Seed/notifications.Templates*.sql).
/// A code without an active template row is skipped with a warning (nothing is sent).
/// </summary>
public static class TemplateCodes
{
    // Orders (buyer)
    public const string OrderPlaced = "order.placed";
    public const string OrderCancelled = "order.cancelled";
    public const string OrderShipped = "order.shipped";
    public const string OrderOutForDelivery = "order.out_for_delivery";
    public const string OrderDelivered = "order.delivered";
    public const string OrderDeliveryAttemptFailed = "order.delivery_failed";
    public const string OrderRto = "order.rto";

    // Orders (seller)
    public const string SellerNewOrder = "seller.order.new";
    public const string SellerOrderCancelled = "seller.order.cancelled";

    // Returns, exchanges and refunds (buyer)
    public const string ReturnRequested = "return.requested";
    public const string ReturnApproved = "return.approved";
    public const string ReturnRejected = "return.rejected";
    public const string ReturnPickedUp = "return.picked_up";
    public const string ReturnUpdate = "return.update";
    public const string ReturnRefundStarted = "return.refund_started";
    public const string ExchangeReceived = "exchange.received";
    public const string ExchangeReplacementShipped = "exchange.replacement_shipped";
    public const string ExchangeCompleted = "exchange.completed";
    public const string RefundProcessed = "refund.processed";

    // Returns (seller)
    public const string SellerReturnRequested = "seller.return.requested";

    // Seller account and products
    public const string SellerApplicationSubmitted = "seller.account.submitted";
    public const string SellerApplicationUnderReview = "seller.account.under_review";
    public const string SellerApplicationActionRequired = "seller.account.action_required";
    public const string SellerApproved = "seller.account.approved";
    public const string SellerReinstated = "seller.account.reinstated";
    public const string SellerRejected = "seller.account.rejected";
    public const string SellerSuspended = "seller.account.suspended";
    public const string SellerProductApproved = "seller.product.approved";
    public const string SellerProductRejected = "seller.product.rejected";
    public const string SellerProductDisabled = "seller.product.disabled";

    // Reviews and questions
    public const string ReviewPublished = "review.published";
    public const string ReviewRejected = "review.rejected";
    public const string QuestionAnswered = "question.answered";
    public const string SellerNewQuestion = "seller.question.new";
    public const string SellerNewReview = "seller.review.new";

    // Support
    public const string TicketCreated = "ticket.created";
    public const string TicketReplied = "ticket.replied";
    public const string TicketResolved = "ticket.resolved";

    // Admin alerts (AdminAlertOutbox): email to the admin inbox + every admin's bell
    public const string AdminTicketNew = "admin.ticket.new";
    public const string AdminContactNew = "admin.contact.new";

    // Finance (seller payouts)
    public const string SellerPayoutGenerated = "seller.payout.generated";
    public const string SellerPayoutPaid = "seller.payout.paid";
}

/// <summary>
/// "Notifications.AdminAlert": something the VIENTO team must act on (new ticket, contact message). The handler
/// emails the admin inbox (setting support.adminInboxEmail) and puts the alert in every active admin's bell.
/// </summary>
public sealed record AdminAlert(string TemplateCode, IReadOnlyDictionary<string, string?> Data, string? Link);

public static class AdminAlertOutbox
{
    public const string MessageType = "Notifications.AdminAlert";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Queue inside the same unit of work as the business change.</summary>
    public static Task EnqueueAdminAlertAsync(this IOutboxRepository outbox, string templateCode, string? link,
        CancellationToken cancellationToken, params (string Key, string? Value)[] data) =>
        outbox.EnqueueAsync(MessageType, JsonSerializer.Serialize(
            new AdminAlert(templateCode, data.ToDictionary(d => d.Key, d => d.Value, StringComparer.OrdinalIgnoreCase), link), Json), cancellationToken);

    public static AdminAlert? Read(OutboxMessage message) => JsonSerializer.Deserialize<AdminAlert>(message.Payload, Json);
}

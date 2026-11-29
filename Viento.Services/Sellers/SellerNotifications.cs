using System.Text.Json;
using Microsoft.Extensions.Logging;
using Viento.DataAccess.IRepositories;
using Viento.Models.Outbox;
using Viento.Models.Sellers;
using Viento.Services.Infrastructure.Messaging;
using Viento.Services.Infrastructure.Outbox;

namespace Viento.Services.Sellers;

/// <summary>Outbox payload for "Sellers.StatusChanged". Contains everything needed to notify, so the handler does no lookups.</summary>
public sealed record SellerStatusChangedEvent(
    long SellerId,
    string SellerCode,
    string? StoreName,
    SellerStatus? FromStatus,
    SellerStatus ToStatus,
    string? Reason,
    string OwnerMobileE164,
    string? OwnerFirstName,
    string? OwnerEmail);

internal static class SellerEvents
{
    public const string StatusChanged = "Sellers.StatusChanged";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Call inside the same unit of work as the status change so the message exists only if the change commits.</summary>
    public static Task EnqueueStatusChangedAsync(this IOutboxRepository outbox, SellerStatusChangedEvent e, CancellationToken cancellationToken) =>
        outbox.EnqueueAsync(StatusChanged, JsonSerializer.Serialize(e, Json), cancellationToken);

    public static SellerStatusChangedEvent? Read(OutboxMessage message) =>
        JsonSerializer.Deserialize<SellerStatusChangedEvent>(message.Payload, Json);
}

/// <summary>SMS (and email when the seller has one) for every seller status change. Runs from the outbox dispatcher.</summary>
internal sealed class SellerStatusChangedHandler(ISmsSender sms, IEmailSender email, ILogger<SellerStatusChangedHandler> logger)
    : IOutboxMessageHandler
{
    public string MessageType => SellerEvents.StatusChanged;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var e = SellerEvents.Read(message) ?? throw new InvalidOperationException("Empty seller status payload.");
        var store = string.IsNullOrWhiteSpace(e.StoreName) ? "your store" : e.StoreName;
        var (subject, text) = Compose(e, store);
        if (text is null)
        {
            logger.LogDebug("No notification for seller {SellerCode} moving to {Status}.", e.SellerCode, e.ToStatus);
            return;
        }

        await sms.SendAsync(new SmsMessage(e.OwnerMobileE164, $"VIENTO: {text}"), cancellationToken);

        if (!string.IsNullOrWhiteSpace(e.OwnerEmail))
        {
            var hello = string.IsNullOrWhiteSpace(e.OwnerFirstName) ? "Hello" : $"Hello {e.OwnerFirstName}";
            var html = $"<p>{System.Net.WebUtility.HtmlEncode(hello)},</p><p>{System.Net.WebUtility.HtmlEncode(text)}</p>" +
                       $"<p>Seller ID: {e.SellerCode}</p><p>Team VIENTO</p>";
            await email.SendAsync(new EmailMessage(e.OwnerEmail, subject, html, $"{hello},\n\n{text}\n\nSeller ID: {e.SellerCode}"), cancellationToken);
        }
    }

    private static (string Subject, string? Text) Compose(SellerStatusChangedEvent e, string store) => e.ToStatus switch
    {
        SellerStatus.Submitted => ("We received your seller application",
            $"We received the seller application for {store}. Our team usually reviews it within 2 working days."),
        SellerStatus.UnderReview => ("Your seller application is under review",
            $"Your seller application for {store} is now being reviewed."),
        SellerStatus.ActionRequired => ("Action needed on your seller application",
            $"Your seller application for {store} needs changes: {e.Reason} Please sign in to update it."),
        SellerStatus.Approved when e.FromStatus == SellerStatus.Suspended => ("Your seller account is active again",
            $"{store} has been reinstated. You can sell on VIENTO again."),
        SellerStatus.Approved => ("Your seller account is approved",
            $"Congratulations! {store} is approved. You can now start listing products on VIENTO."),
        SellerStatus.Rejected => ("Update on your seller application",
            $"We could not approve the seller application for {store}. Reason: {e.Reason}"),
        SellerStatus.Suspended => ("Your seller account is suspended",
            $"{store} has been suspended. Reason: {e.Reason} Contact seller support for help."),
        _ => (string.Empty, null),
    };
}

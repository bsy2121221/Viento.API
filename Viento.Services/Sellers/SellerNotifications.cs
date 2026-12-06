using Viento.Services.Notifications;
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

/// <summary>Seller account status changes, sent through the seller.account.* templates. Runs from the outbox dispatcher.</summary>
internal sealed class SellerStatusChangedHandler(INotificationDispatcher dispatcher, ILogger<SellerStatusChangedHandler> logger)
    : IOutboxMessageHandler
{
    public string MessageType => SellerEvents.StatusChanged;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var e = SellerEvents.Read(message) ?? throw new InvalidOperationException("Empty seller status payload.");
        var code = e.ToStatus switch
        {
            SellerStatus.Submitted => TemplateCodes.SellerApplicationSubmitted,
            SellerStatus.UnderReview => TemplateCodes.SellerApplicationUnderReview,
            SellerStatus.ActionRequired => TemplateCodes.SellerApplicationActionRequired,
            SellerStatus.Approved when e.FromStatus == SellerStatus.Suspended => TemplateCodes.SellerReinstated,
            SellerStatus.Approved => TemplateCodes.SellerApproved,
            SellerStatus.Rejected => TemplateCodes.SellerRejected,
            SellerStatus.Suspended => TemplateCodes.SellerSuspended,
            _ => null,
        };
        if (code is null)
        {
            logger.LogDebug("No notification for seller {SellerCode} moving to {Status}.", e.SellerCode, e.ToStatus);
            return;
        }

        var link = e.ToStatus == SellerStatus.Approved ? "/seller/dashboard" : "/seller/onboarding";
        await dispatcher.DispatchAsync(new NotificationRequest(code,
            new NotificationRecipient(null, e.OwnerMobileE164, e.OwnerEmail, e.OwnerFirstName),
            new Dictionary<string, string?>
            {
                ["storeName"] = string.IsNullOrWhiteSpace(e.StoreName) ? "your store" : e.StoreName,
                ["sellerCode"] = e.SellerCode,
                ["reason"] = e.Reason?.Trim().TrimEnd('.'),
            }, link), message.MessageId.ToString("N"), cancellationToken);
    }
}

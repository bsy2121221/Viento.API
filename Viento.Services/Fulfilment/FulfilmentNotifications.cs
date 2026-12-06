using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Viento.DataAccess.IRepositories;
using Viento.Models.Outbox;
using Viento.Services.Commerce;
using Viento.Services.Infrastructure.Messaging;
using Viento.Services.Infrastructure.Outbox;
using Viento.Services.Notifications;

namespace Viento.Services.Fulfilment;

/// <summary>
/// Phase 5 outbox payload for "Notifications.Direct" (text written when the event happened). Phase 6 sends templated
/// notifications instead (<see cref="NotificationRequest"/>); this type and its handler stay only so messages queued
/// before the upgrade are still delivered.
/// </summary>
public sealed record DirectNotice(string? MobileE164, string? Email, string Sms, string? Subject, string? EmailText);

internal static class Notices
{
    public const string Direct = "Notifications.Direct";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Queues a templated notification (inside the caller's unit of work).</summary>
    public static Task EnqueueNoticeAsync(this IOutboxRepository outbox, NotificationRequest notice, CancellationToken cancellationToken) =>
        outbox.EnqueueNotificationAsync(notice, cancellationToken);

    public static DirectNotice? Read(OutboxMessage message) => JsonSerializer.Deserialize<DirectNotice>(message.Payload, Json);

    public static string Rupees(decimal value) => PricingEngine.Rupees(value);

    /// <summary>A templated notification. Without <paramref name="userId"/> the user is found by mobile (for the in-app bell).</summary>
    public static NotificationRequest Make(string templateCode, long? userId, string? mobile, string? email, string? name, string? link,
        params (string Key, string? Value)[] data) =>
        new(templateCode, new NotificationRecipient(userId, mobile, email, FirstName(name)),
            data.ToDictionary(d => d.Key, d => d.Value, StringComparer.OrdinalIgnoreCase), link);

    public static string Plural(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";

    public static string OrderLink(string orderNumber) => $"/orders/{orderNumber}";
    public static string ReturnLink(string returnNumber) => $"/returns/{returnNumber}";
    public static string SellerOrderLink(string subOrderNumber) => $"/seller/orders/{subOrderNumber}";
    public static string SellerReturnLink(string returnNumber) => $"/seller/returns/{returnNumber}";

    private static string? FirstName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
}

/// <summary>Delivers Phase 5 "Notifications.Direct" messages still in the outbox after the Phase 6 upgrade.</summary>
internal sealed class DirectNoticeHandler(ISmsSender sms, IEmailSender email, ILogger<DirectNoticeHandler> logger) : IOutboxMessageHandler
{
    public string MessageType => Notices.Direct;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var n = Notices.Read(message) ?? throw new InvalidOperationException("Empty notice payload.");
        if (!string.IsNullOrWhiteSpace(n.MobileE164))
            await sms.SendAsync(new SmsMessage(n.MobileE164, n.Sms), cancellationToken);

        if (!string.IsNullOrWhiteSpace(n.Email) && !string.IsNullOrWhiteSpace(n.Subject))
        {
            var text = n.EmailText ?? n.Sms;
            var html = string.Join("", text.Split('\n').Select(p => $"<p>{WebUtility.HtmlEncode(p)}</p>")) + "<p>Team VIENTO</p>";
            await email.SendAsync(new EmailMessage(n.Email, n.Subject, html, text + "\n\nTeam VIENTO"), cancellationToken);
        }
        logger.LogDebug("Legacy notice sent: {Subject}", n.Subject);
    }
}

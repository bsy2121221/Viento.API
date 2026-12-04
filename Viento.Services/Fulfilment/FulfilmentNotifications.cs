using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Viento.DataAccess.IRepositories;
using Viento.Models.Outbox;
using Viento.Services.Commerce;
using Viento.Services.Infrastructure.Messaging;
using Viento.Services.Infrastructure.Outbox;

namespace Viento.Services.Fulfilment;

/// <summary>
/// Outbox payload for "Notifications.Direct": an SMS (and email when there is an address) whose text is written when
/// the event happens, inside the same unit of work as the change. Used for shipping, cancellation, return and refund
/// updates. The full template set (DLT ids, preferences, in-app bell) arrives in Phase 6.
/// </summary>
public sealed record DirectNotice(string? MobileE164, string? Email, string Sms, string? Subject, string? EmailText);

internal static class Notices
{
    public const string Direct = "Notifications.Direct";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Task EnqueueNoticeAsync(this IOutboxRepository outbox, DirectNotice notice, CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(notice.MobileE164) && string.IsNullOrWhiteSpace(notice.Email)
            ? Task.CompletedTask
            : outbox.EnqueueAsync(Direct, JsonSerializer.Serialize(notice, Json), cancellationToken);

    public static DirectNotice? Read(OutboxMessage message) => JsonSerializer.Deserialize<DirectNotice>(message.Payload, Json);

    public static string Rupees(decimal value) => PricingEngine.Rupees(value);

    public static DirectNotice Buyer(string mobile, string? email, string subject, string text) =>
        new(mobile, email, "VIENTO: " + text, subject, text);
}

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
        logger.LogDebug("Notice sent: {Subject}", n.Subject);
    }
}

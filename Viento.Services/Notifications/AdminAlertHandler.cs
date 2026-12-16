using Microsoft.Extensions.Logging;
using Viento.DataAccess.IRepositories.Identity;
using Viento.Models.Notifications;
using Viento.Models.Outbox;
using Viento.Services.Content;
using Viento.Services.Infrastructure.Outbox;

namespace Viento.Services.Notifications;

/// <summary>Where admin alerts go. The inbox address is the admin setting support.adminInboxEmail.</summary>
public static class AdminInbox
{
    public const string SettingKey = "support.adminInboxEmail";
    public const string DefaultAddress = "admin@vientobazar.com";
}

/// <summary>
/// "Notifications.AdminAlert": one email to the admin inbox and one bell notification per active admin.
/// Dedup keys per recipient make an outbox retry harmless (channels already delivered are skipped).
/// </summary>
internal sealed class AdminAlertHandler(
    INotificationDispatcher dispatcher,
    IUserAccountRepository accounts,
    IPlatformSettings settings,
    ILogger<AdminAlertHandler> logger) : IOutboxMessageHandler
{
    public string MessageType => AdminAlertOutbox.MessageType;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var alert = AdminAlertOutbox.Read(message) ?? throw new InvalidOperationException("Empty admin alert payload.");
        var key = message.MessageId.ToString("N");

        var inbox = (await settings.GetAsync(AdminInbox.SettingKey, cancellationToken))?.Trim();
        if (string.IsNullOrWhiteSpace(inbox)) inbox = AdminInbox.DefaultAddress;

        await dispatcher.DispatchAsync(new NotificationRequest(alert.TemplateCode,
            new NotificationRecipient(null, null, inbox, "VIENTO team"), alert.Data, alert.Link, [NotificationChannel.Email]),
            $"{key}:inbox", cancellationToken);

        var admins = await accounts.ListAdminIdsAsync(cancellationToken);
        foreach (var adminId in admins)
            await dispatcher.DispatchAsync(new NotificationRequest(alert.TemplateCode,
                new NotificationRecipient(adminId, null, null), alert.Data, alert.Link, [NotificationChannel.InApp]),
                $"{key}:u{adminId}", cancellationToken);

        logger.LogInformation("Admin alert {Code} sent to {Inbox} and {Count} admin bell(s).", alert.TemplateCode, inbox, admins.Count);
    }
}

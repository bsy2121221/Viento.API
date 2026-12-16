using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.DataAccess.IRepositories.Identity;
using Viento.DataAccess.IRepositories.Notifications;
using Viento.Models.Notifications;
using Viento.Models.Outbox;
using Viento.Services.Infrastructure.Messaging;
using Viento.Services.Infrastructure.Outbox;

namespace Viento.Services.Notifications;

/// <summary>Bound from the "Notifications" section.</summary>
public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    /// <summary>Storefront address used to turn a link such as /orders/VN1 into an absolute URL in SMS and email.</summary>
    public string PublicBaseUrl { get; set; } = "http://localhost:5173";

    /// <summary>How long the template set is cached (an admin edit clears it at once on this server).</summary>
    public int TemplateCacheMinutes { get; set; } = 5;
}

/// <summary>Active templates by code, cached in memory.</summary>
public interface INotificationTemplateCache
{
    Task<IReadOnlyList<TemplateRecord>> GetAsync(string code, CancellationToken cancellationToken = default);
    void Invalidate();
}

internal sealed class NotificationTemplateCache(INotificationRepository repository, IMemoryCache cache, IOptions<NotificationOptions> options)
    : INotificationTemplateCache
{
    private const string Key = "notifications:templates";

    public async Task<IReadOnlyList<TemplateRecord>> GetAsync(string code, CancellationToken cancellationToken = default)
    {
        var all = await cache.GetOrCreateAsync(Key, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(Math.Max(1, options.Value.TemplateCacheMinutes));
            var rows = await repository.ListActiveTemplatesAsync(cancellationToken);
            return rows.GroupBy(t => t.Code, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<TemplateRecord>)g.OrderBy(t => t.Channel).ToList(), StringComparer.OrdinalIgnoreCase);
        });
        return all is not null && all.TryGetValue(code, out var list) ? list : [];
    }

    public void Invalidate() => cache.Remove(Key);
}

/// <summary>{{placeholder}} substitution shared by the dispatcher and the admin preview.</summary>
public static partial class TemplateText
{
    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_.]+)\s*\}\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex Spaces();

    public static IReadOnlyList<string> Placeholders(params string?[] texts) =>
        texts.Where(t => !string.IsNullOrEmpty(t))
            .SelectMany(t => Placeholder().Matches(t!).Select(m => m.Groups[1].Value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Fills the placeholders. Unknown keys become empty; <paramref name="encode"/> HTML-encodes the values.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, string?> data, bool encode = false)
    {
        var text = Placeholder().Replace(template.Replace("\r\n", "\n"), m =>
        {
            var value = data.TryGetValue(m.Groups[1].Value, out var v) ? v ?? string.Empty : string.Empty;
            return encode ? WebUtility.HtmlEncode(value) : value;
        });
        // An empty optional placeholder ("... AWB 123. {{trackText}}") must not leave double spaces behind.
        return string.Join('\n', text.Split('\n').Select(line => Spaces().Replace(line, " ").TrimEnd())).Trim();
    }
}

/// <summary>Sends one templated notification on every channel its template set defines.</summary>
public interface INotificationDispatcher
{
    /// <param name="dedupKey">Unique per recipient and event (e.g. the outbox message id). Makes a re-delivery harmless.</param>
    Task DispatchAsync(NotificationRequest request, string dedupKey, CancellationToken cancellationToken = default);
}

internal sealed partial class NotificationDispatcher(
    INotificationTemplateCache templates,
    INotificationRepository repository,
    IUserRepository users,
    ISmsSender sms,
    IEmailSender email,
    IWhatsAppNotificationSender whatsApp,
    IOptionsMonitor<WhatsAppOptions> whatsAppOptions,
    IOptions<NotificationOptions> options,
    ILogger<NotificationDispatcher> logger) : INotificationDispatcher
{
    public async Task DispatchAsync(NotificationRequest request, string dedupKey, CancellationToken cancellationToken = default)
    {
        var set = await templates.GetAsync(request.TemplateCode, cancellationToken);
        if (set.Count == 0)
        {
            logger.LogWarning("No active template for notification {Code}; nothing sent.", request.TemplateCode);
            return;
        }

        var to = await ResolveAsync(request.To, cancellationToken);
        var link = AbsoluteLink(request.Link);
        var data = new Dictionary<string, string?>(request.Data, StringComparer.OrdinalIgnoreCase)
        {
            ["name"] = string.IsNullOrWhiteSpace(to.Name) ? "there" : to.Name.Trim(),
            ["link"] = link ?? string.Empty,
        };
        foreach (var (k, v) in request.Data) data[k] = v; // the caller's values win (e.g. a custom name)

        PreferenceRecord? preference = null;
        if (to.UserId is long uid && set.Any(t => !t.IsTransactional && t.Channel != NotificationChannel.InApp))
            preference = (await repository.ListPreferencesAsync(uid, cancellationToken))
                .FirstOrDefault(p => string.Equals(p.Category, set[0].Category, StringComparison.OrdinalIgnoreCase));

        // Every channel is attempted; the first failure is re-thrown at the end so the outbox retries (channels that
        // already went out are skipped next time thanks to the dedup keys).
        Exception? failure = null;
        foreach (var t in set.Where(t => request.Channels is null || request.Channels.Contains(t.Channel)))
        {
            try
            {
                switch (t.Channel)
                {
                    case NotificationChannel.InApp when to.UserId is long userId:
                        await repository.CreateNotificationAsync(userId, t.Code, t.Category,
                            TemplateText.Render(t.Subject ?? t.Name, data), TemplateText.Render(t.Body, data), request.Link,
                            $"{dedupKey}:app", cancellationToken);
                        break;

                    case NotificationChannel.Sms when !string.IsNullOrWhiteSpace(to.MobileE164):
                        await SendSmsAsync(t, to, data, t.IsTransactional || preference?.SmsEnabled != false, $"{dedupKey}:sms", cancellationToken);
                        break;

                    case NotificationChannel.WhatsApp when to.MobileE164 is { Length: > 0 } waMobile && waMobile.StartsWith('+'):
                        await SendWhatsAppAsync(t, to, data, request.Link, t.IsTransactional || preference?.WhatsAppEnabled != false,
                            $"{dedupKey}:whatsapp", cancellationToken);
                        break;

                    case NotificationChannel.Email when !string.IsNullOrWhiteSpace(to.Email):
                        await SendEmailAsync(t, to, data, link, t.IsTransactional || preference?.EmailEnabled != false, $"{dedupKey}:email",
                            cancellationToken);
                        break;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Notification {Code} on {Channel} failed.", t.Code, t.Channel);
                failure ??= ex;
            }
        }

        if (failure is not null) throw new InvalidOperationException($"Notification {request.TemplateCode} failed: {failure.Message}", failure);
    }

    private async Task SendSmsAsync(TemplateRecord t, NotificationRecipient to, IReadOnlyDictionary<string, string?> data, bool allowed,
        string dedupKey, CancellationToken cancellationToken)
    {
        var text = TemplateText.Render(t.Body, data);
        var begin = await repository.BeginDeliveryAsync(new DeliveryLogWrite(NotificationChannel.Sms, to.UserId, t.Code, MaskMobile(to.MobileE164!),
            null, text, t.DltTemplateId, dedupKey, allowed ? DeliveryStatus.Sending : DeliveryStatus.Skipped), cancellationToken);
        if (!begin.Proceed) return;

        try
        {
            await sms.SendAsync(new SmsMessage(to.MobileE164!, text, t.DltTemplateId), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await repository.CompleteDeliveryAsync(NotificationChannel.Sms, begin.LogId, DeliveryStatus.Failed, ex.Message, CancellationToken.None);
            throw;
        }
        await repository.CompleteDeliveryAsync(NotificationChannel.Sms, begin.LogId, DeliveryStatus.Sent, null, CancellationToken.None);
    }

    /// <summary>
    /// WhatsApp goes out only as an approved Meta template: the name, language and ordered body variables come from
    /// WhatsApp:Meta:NotificationTemplates[code] (read on every send, so a config change needs no redeploy). The DB body is
    /// only rendered for the log. No mapping (or no Meta credentials) = not sent, and not an error.
    /// </summary>
    private async Task SendWhatsAppAsync(TemplateRecord t, NotificationRecipient to, IReadOnlyDictionary<string, string?> data, string? relativeLink,
        bool allowed, string dedupKey, CancellationToken cancellationToken)
    {
        var options = whatsAppOptions.CurrentValue.Meta;
        var mapping = options.FindNotificationTemplate(t.Code);
        if (mapping is null)
        {
            logger.LogDebug("WhatsApp template for {Code} is not configured (WhatsApp:Meta:NotificationTemplates); skipped.", t.Code);
            return;
        }
        if (!whatsApp.IsConfigured)
        {
            logger.LogDebug("WhatsApp is not configured (Meta PhoneNumberId / AccessToken); {Code} skipped.", t.Code);
            return;
        }

        var values = new Dictionary<string, string?>(data, StringComparer.OrdinalIgnoreCase);
        if (!values.ContainsKey("linkPath")) values["linkPath"] = relativeLink?.TrimStart('/') ?? string.Empty;

        var parameters = mapping.BodyParameters.Select(p => WhatsAppParameter(p, values)).ToList();
        var button = string.IsNullOrWhiteSpace(mapping.ButtonUrlParameter) ? null : WhatsAppParameter(mapping.ButtonUrlParameter, values);
        var templateName = mapping.Name.Trim();
        var language = string.IsNullOrWhiteSpace(mapping.Language) ? options.TemplateLanguage : mapping.Language.Trim();

        var logBody = TemplateText.Render(t.Body, values);
        if (parameters.Count > 0) logBody += "\n[" + string.Join(" | ", parameters.Select((p, i) => $"{i + 1}={p}")) + "]";
        if (button is not null) logBody += $"\n[button={button}]";

        var begin = await repository.BeginDeliveryAsync(new DeliveryLogWrite(NotificationChannel.WhatsApp, to.UserId, t.Code,
            MaskMobile(to.MobileE164!), null, logBody.Length > 1000 ? logBody[..1000] : logBody, null, dedupKey,
            allowed ? DeliveryStatus.Sending : DeliveryStatus.Skipped, templateName), cancellationToken);
        if (!begin.Proceed) return;

        try
        {
            await whatsApp.SendTemplateAsync(new WhatsAppTemplateMessage(to.MobileE164!, templateName, language, parameters, button), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await repository.CompleteDeliveryAsync(NotificationChannel.WhatsApp, begin.LogId, DeliveryStatus.Failed, ex.Message, CancellationToken.None);
            throw;
        }
        await repository.CompleteDeliveryAsync(NotificationChannel.WhatsApp, begin.LogId, DeliveryStatus.Sent, null, CancellationToken.None);
    }

    /// <summary>Max length of one template variable (Meta's limit for the whole body is 1024).</summary>
    internal const int WhatsAppParameterMaxLength = 1024;

    /// <summary>
    /// One configured body variable: a data key ("orderNumber") or a text with {{placeholders}}. Missing keys render empty.
    /// Meta rejects variables that are empty or contain new lines, tabs or more than 4 spaces in a row, so those are cleaned
    /// and an empty value is sent as "-".
    /// </summary>
    internal static string WhatsAppParameter(string spec, IReadOnlyDictionary<string, string?> data)
    {
        var template = spec.Contains("{{", StringComparison.Ordinal) ? spec : "{{" + spec.Trim() + "}}";
        var value = WhitespaceRun().Replace(TemplateText.Render(template, data), " ").Trim();
        if (value.Length == 0) return "-";
        return value.Length <= WhatsAppParameterMaxLength ? value : value[..(WhatsAppParameterMaxLength - 1)] + "…";
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRun();

    private async Task SendEmailAsync(TemplateRecord t, NotificationRecipient to, IReadOnlyDictionary<string, string?> data, string? link,
        bool allowed, string dedupKey, CancellationToken cancellationToken)
    {
        var subject = TemplateText.Render(t.Subject ?? t.Name, data);
        var begin = await repository.BeginDeliveryAsync(new DeliveryLogWrite(NotificationChannel.Email, to.UserId, t.Code, MaskEmail(to.Email!),
            subject, null, null, dedupKey, allowed ? DeliveryStatus.Sending : DeliveryStatus.Skipped), cancellationToken);
        if (!begin.Proceed) return;

        var text = TemplateText.Render(t.Body, data);
        var html = new StringBuilder();
        foreach (var paragraph in TemplateText.Render(t.Body, data, encode: true).Split("\n\n"))
            html.Append("<p>").Append(paragraph.Replace("\n", "<br>")).Append("</p>");
        if (link is not null && !t.Body.Contains("{{link}}", StringComparison.OrdinalIgnoreCase))
            html.Append($"<p><a href=\"{WebUtility.HtmlEncode(link)}\" style=\"display:inline-block;padding:10px 18px;background:#0b1f45;color:#fff;border-radius:999px;text-decoration:none\">View on VIENTO</a></p>");
        html.Append("<p>Team VIENTO</p>");

        try
        {
            await email.SendAsync(new EmailMessage(to.Email!, subject, html.ToString(),
                text + (link is null ? string.Empty : $"\n\n{link}") + "\n\nTeam VIENTO"), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await repository.CompleteDeliveryAsync(NotificationChannel.Email, begin.LogId, DeliveryStatus.Failed, ex.Message, CancellationToken.None);
            throw;
        }
        await repository.CompleteDeliveryAsync(NotificationChannel.Email, begin.LogId, DeliveryStatus.Sent, null, CancellationToken.None);
    }

    /// <summary>Fills in what the event did not carry: the user id from the mobile (for the bell) or the contact details from the user.</summary>
    private async Task<NotificationRecipient> ResolveAsync(NotificationRecipient to, CancellationToken cancellationToken)
    {
        if (to.UserId is null && !string.IsNullOrWhiteSpace(to.MobileE164))
        {
            var user = await users.GetAuthByMobileAsync(to.MobileE164, cancellationToken);
            return user is null ? to : to with { UserId = user.User.Id, Email = to.Email ?? user.User.Email };
        }
        if (to.UserId is long id && (string.IsNullOrWhiteSpace(to.MobileE164) || to.Email is null))
        {
            var user = await users.GetAuthByIdAsync(id, cancellationToken);
            if (user is not null)
                return to with
                {
                    MobileE164 = string.IsNullOrWhiteSpace(to.MobileE164) ? user.User.MobileE164 : to.MobileE164,
                    Email = to.Email ?? user.User.Email,
                };
        }
        return to;
    }

    private string? AbsoluteLink(string? link)
    {
        if (string.IsNullOrWhiteSpace(link)) return null;
        if (link.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || link.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return link;
        return options.Value.PublicBaseUrl.TrimEnd('/') + "/" + link.TrimStart('/');
    }

    internal static string MaskMobile(string mobile) =>
        mobile.Length <= 7 ? "******" : mobile[..3] + new string('*', mobile.Length - 7) + mobile[^4..];

    internal static string MaskEmail(string address)
    {
        var at = address.IndexOf('@');
        if (at <= 0) return "***";
        var local = address[..at];
        return (local.Length <= 2 ? local[..1] : local[..2]) + "***" + address[at..];
    }
}

/// <summary>"Notifications.Send": one templated notification queued by any module.</summary>
internal sealed class NotificationSendHandler(INotificationDispatcher dispatcher) : IOutboxMessageHandler
{
    public string MessageType => NotificationOutbox.MessageType;

    public Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var request = NotificationOutbox.Read(message) ?? throw new InvalidOperationException("Empty notification payload.");
        return dispatcher.DispatchAsync(request, message.MessageId.ToString("N"), cancellationToken);
    }
}

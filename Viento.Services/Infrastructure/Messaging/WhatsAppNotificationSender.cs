using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Viento.Services.Infrastructure.Messaging;

/// <summary>A marketplace notification as an approved WhatsApp template: name, language and ordered body variables.</summary>
public sealed record WhatsAppTemplateMessage(
    string MobileE164,
    string TemplateName,
    string Language,
    IReadOnlyList<string> BodyParameters,
    string? ButtonUrlParameter = null);

/// <summary>Sends notification templates (order placed, shipped, ...) on WhatsApp. OTPs use <see cref="IWhatsAppOtpSender"/>.</summary>
public interface IWhatsAppNotificationSender
{
    /// <summary>True when the sender can actually deliver (Meta credentials set) or is the dev console sender.</summary>
    bool IsConfigured { get; }

    /// <summary>Throws when the message could not be sent.</summary>
    Task SendTemplateAsync(WhatsAppTemplateMessage message, CancellationToken cancellationToken = default);
}

/// <summary>Development sender: writes the WhatsApp template and its parameters to the log instead of sending it.</summary>
internal sealed class ConsoleWhatsAppNotificationSender(ILogger<ConsoleWhatsAppNotificationSender> logger) : IWhatsAppNotificationSender
{
    public bool IsConfigured => true;

    public Task SendTemplateAsync(WhatsAppTemplateMessage message, CancellationToken cancellationToken = default)
    {
        logger.LogWarning("[DEV WHATSAPP] To {Mobile}: template {Template} ({Language}) params [{Params}]{Button}",
            message.MobileE164, message.TemplateName, message.Language,
            string.Join(" | ", message.BodyParameters.Select((p, i) => $"{i + 1}={p}")),
            message.ButtonUrlParameter is null ? string.Empty : $" button={message.ButtonUrlParameter}");
        return Task.CompletedTask;
    }
}

/// <summary>WhatsApp Cloud API template message with body parameters (and an optional dynamic URL button).</summary>
internal sealed class MetaWhatsAppNotificationSender(HttpClient http, IOptions<WhatsAppOptions> options, ILogger<MetaWhatsAppNotificationSender> logger)
    : IWhatsAppNotificationSender
{
    private readonly MetaWhatsAppOptions _options = options.Value.Meta;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.PhoneNumberId) && !string.IsNullOrWhiteSpace(_options.AccessToken);

    public async Task SendTemplateAsync(WhatsAppTemplateMessage message, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured) throw new InvalidOperationException("WhatsApp (Meta) is not configured: set WhatsApp:Meta PhoneNumberId and AccessToken.");

        var components = new JsonArray();
        if (message.BodyParameters.Count > 0)
            components.Add(new JsonObject
            {
                ["type"] = "body",
                ["parameters"] = new JsonArray(message.BodyParameters
                    .Select(p => (JsonNode)new JsonObject { ["type"] = "text", ["text"] = p }).ToArray()),
            });
        if (!string.IsNullOrEmpty(message.ButtonUrlParameter))
            components.Add(new JsonObject
            {
                ["type"] = "button",
                ["sub_type"] = "url",
                ["index"] = "0",
                ["parameters"] = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = message.ButtonUrlParameter } },
            });

        await MetaWhatsAppApi.SendTemplateAsync(http, _options, message.MobileE164, message.TemplateName, message.Language, components,
            logger, "notification", cancellationToken);
    }
}

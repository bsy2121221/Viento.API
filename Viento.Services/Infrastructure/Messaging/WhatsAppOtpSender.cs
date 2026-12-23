using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Viento.Services.Infrastructure.Messaging;

/// <summary>Bound from the "WhatsApp" section. Used to send login/sign-up OTPs on WhatsApp while SMS (DLT) is not ready.</summary>
public sealed class WhatsAppOptions
{
    public const string SectionName = "WhatsApp";

    /// <summary>"Console" (development: writes the OTP to the log) or "Meta" (WhatsApp Cloud API).</summary>
    public string Provider { get; set; } = "Console";

    public MetaWhatsAppOptions Meta { get; set; } = new();

    public bool IsMeta => string.Equals(Provider, "Meta", StringComparison.OrdinalIgnoreCase);
}

public sealed class MetaWhatsAppOptions
{
    public string BaseUrl { get; set; } = "https://graph.facebook.com/";
    public string ApiVersion { get; set; } = "v21.0";

    /// <summary>"Phone number ID" from Meta developer console → WhatsApp → API Setup (not the phone number itself).</summary>
    public string PhoneNumberId { get; set; } = string.Empty;

    /// <summary>Permanent System User access token with whatsapp_business_messaging. Keep it out of source control.</summary>
    public string AccessToken { get; set; } = string.Empty;

    /// <summary>Name of the approved AUTHENTICATION template, e.g. "viento_otp".</summary>
    public string OtpTemplateName { get; set; } = string.Empty;

    /// <summary>Template language code exactly as approved, e.g. "en" or "en_US".</summary>
    public string TemplateLanguage { get; set; } = "en";

    /// <summary>Authentication templates with a "Copy code" button need the code passed to the button too. Set false if the template has no button.</summary>
    public bool CopyCodeButton { get; set; } = true;

    /// <summary>Shared secret for Meta webhook GET verification (hub.verify_token). Same value entered in Meta console.</summary>
    public string WebhookVerifyToken { get; set; } = string.Empty;

    /// <summary>Optional. Meta App Secret for validating X-Hub-Signature-256 on POST. If empty, skip signature check but log a warning.</summary>
    public string AppSecret { get; set; } = string.Empty;

    /// <summary>
    /// Marketplace notifications on WhatsApp, keyed by notification template code (e.g. "order.placed"). Each entry names an
    /// approved Meta UTILITY template and the order of its body variables. A code that is missing here (or has no name) is
    /// not sent on WhatsApp. This is the source of truth for the Meta template; the DB WhatsApp row is only the preview text.
    /// </summary>
    public Dictionary<string, WhatsAppNotificationTemplate> NotificationTemplates { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The mapping for a notification code, or null when that code is not configured for WhatsApp.</summary>
    public WhatsAppNotificationTemplate? FindNotificationTemplate(string code)
    {
        // The configuration binder may not keep the case-insensitive comparer, so fall back to a scan.
        var entry = NotificationTemplates.TryGetValue(code, out var t)
            ? t
            : NotificationTemplates.FirstOrDefault(kv => string.Equals(kv.Key, code, StringComparison.OrdinalIgnoreCase)).Value;
        return entry is null || string.IsNullOrWhiteSpace(entry.Name) ? null : entry;
    }
}

/// <summary>One WhatsApp:Meta:NotificationTemplates entry.</summary>
public sealed class WhatsAppNotificationTemplate
{
    /// <summary>Approved Meta template name, e.g. "viento_order_placed".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Template language exactly as approved ("en", "en_US"). Empty = Meta:TemplateLanguage.</summary>
    public string? Language { get; set; }

    /// <summary>
    /// Values for the template's body variables {{1}}, {{2}}, ... in order. Each item is a key of the notification data
    /// (same names as the SMS placeholders: "name", "orderNumber", "itemsText", ...) or a text with {{placeholders}}.
    /// </summary>
    public List<string> BodyParameters { get; set; } = [];

    /// <summary>
    /// Optional: value for a dynamic URL button (index 0), as a data key or text with {{placeholders}}. "linkPath" is the
    /// event's page without the leading slash (e.g. "orders/VN2612010001"), for a button URL like https://vientobazar.com/{{1}}.
    /// </summary>
    public string? ButtonUrlParameter { get; set; }
}

/// <summary>Sends an OTP on WhatsApp using an approved authentication template.</summary>
public interface IWhatsAppOtpSender
{
    /// <summary>True when the sender can actually deliver (Meta configured) or is the dev console sender.</summary>
    bool IsConfigured { get; }

    /// <summary>Throws when the message could not be sent.</summary>
    Task SendOtpAsync(string mobileE164, string otp, CancellationToken cancellationToken = default);
}

/// <summary>Development sender: writes the WhatsApp OTP to the log instead of sending it.</summary>
internal sealed class ConsoleWhatsAppOtpSender(ILogger<ConsoleWhatsAppOtpSender> logger) : IWhatsAppOtpSender
{
    public bool IsConfigured => true;

    public Task SendOtpAsync(string mobileE164, string otp, CancellationToken cancellationToken = default)
    {
        logger.LogWarning("[DEV WHATSAPP] To {Mobile}: OTP {Otp}", mobileE164, otp);
        return Task.CompletedTask;
    }
}

/// <summary>WhatsApp Cloud API (graph.facebook.com/{version}/{phone-number-id}/messages) with a template message.</summary>
internal sealed class MetaWhatsAppOtpSender(HttpClient http, IOptions<WhatsAppOptions> options, ILogger<MetaWhatsAppOtpSender> logger)
    : IWhatsAppOtpSender
{
    private readonly MetaWhatsAppOptions _options = options.Value.Meta;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.PhoneNumberId) &&
        !string.IsNullOrWhiteSpace(_options.AccessToken) &&
        !string.IsNullOrWhiteSpace(_options.OtpTemplateName);

    public async Task SendOtpAsync(string mobileE164, string otp, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured) throw new InvalidOperationException("WhatsApp (Meta) is not configured: set WhatsApp:Meta PhoneNumberId, AccessToken and OtpTemplateName.");

        var components = new JsonArray
        {
            new JsonObject
            {
                ["type"] = "body",
                ["parameters"] = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = otp } },
            },
        };
        if (_options.CopyCodeButton)
            components.Add(new JsonObject
            {
                ["type"] = "button",
                ["sub_type"] = "url",
                ["index"] = "0",
                ["parameters"] = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = otp } },
            });

        await MetaWhatsAppApi.SendTemplateAsync(http, _options, mobileE164, _options.OtpTemplateName, _options.TemplateLanguage, components,
            logger, "OTP", cancellationToken);
    }
}

/// <summary>The one Cloud API call both WhatsApp senders make: POST {version}/{phone-number-id}/messages with a template.</summary>
internal static class MetaWhatsAppApi
{
    public static async Task SendTemplateAsync(HttpClient http, MetaWhatsAppOptions options, string mobileE164, string templateName,
        string language, JsonArray components, ILogger logger, string what, CancellationToken cancellationToken)
    {
        var body = new JsonObject
        {
            ["messaging_product"] = "whatsapp",
            ["recipient_type"] = "individual",
            ["to"] = mobileE164.TrimStart('+'), // Meta wants digits only with country code: 91XXXXXXXXXX
            ["type"] = "template",
            ["template"] = new JsonObject
            {
                ["name"] = templateName,
                ["language"] = new JsonObject { ["code"] = language },
                ["components"] = components,
            },
        };

        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"{options.ApiVersion.Trim('/')}/{Uri.EscapeDataString(options.PhoneNumberId)}/messages")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.AccessToken);

        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            // Meta's error body has no secrets or the OTP; log it so template/token problems are easy to see.
            var error = await response.Content.ReadAsStringAsync(cancellationToken);
            logger.LogError("WhatsApp {What} send failed ({Status}): {Error}", what, (int)response.StatusCode, error);
            throw new HttpRequestException($"WhatsApp send failed with HTTP {(int)response.StatusCode}: {Shorten(error)}");
        }
    }

    // Meta's error JSON ({"error":{"message":...,"code":131008,...}}) goes into the delivery log so the admin can see why.
    private static string Shorten(string error) => error.Length <= 300 ? error : error[..300];
}

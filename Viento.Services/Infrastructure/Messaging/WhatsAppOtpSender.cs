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

        var body = new JsonObject
        {
            ["messaging_product"] = "whatsapp",
            ["recipient_type"] = "individual",
            ["to"] = mobileE164.TrimStart('+'), // Meta wants digits only with country code: 91XXXXXXXXXX
            ["type"] = "template",
            ["template"] = new JsonObject
            {
                ["name"] = _options.OtpTemplateName,
                ["language"] = new JsonObject { ["code"] = _options.TemplateLanguage },
                ["components"] = components,
            },
        };

        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"{_options.ApiVersion.Trim('/')}/{Uri.EscapeDataString(_options.PhoneNumberId)}/messages")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.AccessToken);

        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            // Meta's error body has no secrets or the OTP; log it so template/token problems are easy to see.
            var error = await response.Content.ReadAsStringAsync(cancellationToken);
            logger.LogError("WhatsApp OTP send failed ({Status}): {Error}", (int)response.StatusCode, error);
            throw new HttpRequestException($"WhatsApp send failed with HTTP {(int)response.StatusCode}.");
        }
    }
}

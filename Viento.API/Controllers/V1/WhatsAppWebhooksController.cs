using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Viento.API.Common;
using Viento.Models.Common;
using Viento.Services.Infrastructure.Messaging;

namespace Viento.API.Controllers.V1;

/// <summary>
/// Meta WhatsApp Cloud API webhook. Meta developer console (WhatsApp > Configuration > Webhook): callback URL
/// https://{api-host}/api/v1/webhooks/whatsapp with the verify token in WhatsApp:Meta:WebhookVerifyToken. POSTs are
/// checked against X-Hub-Signature-256 when WhatsApp:Meta:AppSecret is set. Events are logged only, for now.
/// </summary>
[Route(ApiRoutes.V1)]
public sealed class WhatsAppWebhooksController(IOptions<WhatsAppOptions> options, ILogger<WhatsAppWebhooksController> logger) : ApiControllerBase
{
    private const int MaxWebhookBytes = 256 * 1024;
    private readonly MetaWhatsAppOptions _meta = options.Value.Meta;

    /// <summary>Meta's subscription check: echoes hub.challenge when hub.verify_token matches.</summary>
    [HttpGet("webhooks/whatsapp")]
    [AllowAnonymous]
    [DisableRateLimiting]
    public IActionResult Verify(
        [FromQuery(Name = "hub.mode")] string? mode,
        [FromQuery(Name = "hub.verify_token")] string? verifyToken,
        [FromQuery(Name = "hub.challenge")] string? challenge)
    {
        if (string.IsNullOrEmpty(_meta.WebhookVerifyToken))
        {
            logger.LogWarning("WhatsApp webhook verification attempted but WhatsApp:Meta:WebhookVerifyToken is not configured");
            return Problem(Error.Forbidden("whatsapp.webhook.not_configured", "Webhook verification is not configured."));
        }

        if (!string.Equals(mode, "subscribe", StringComparison.Ordinal)
            || verifyToken is null
            || !FixedTimeEquals(verifyToken, _meta.WebhookVerifyToken)
            || string.IsNullOrEmpty(challenge))
        {
            logger.LogWarning("WhatsApp webhook verification rejected (mode {Mode})", mode);
            return Problem(Error.Forbidden("whatsapp.webhook.verify_failed", "Webhook verification failed."));
        }

        logger.LogInformation("WhatsApp webhook verified");
        return Content(challenge, "text/plain");
    }

    /// <summary>Message and status events from Meta. Always answers 200 for accepted payloads so Meta does not retry.</summary>
    [HttpPost("webhooks/whatsapp")]
    [AllowAnonymous]
    [DisableRateLimiting]
    [RequestSizeLimit(MaxWebhookBytes)]
    public async Task<IActionResult> Receive(CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await Request.Body.CopyToAsync(buffer, cancellationToken);
        var body = buffer.ToArray();

        if (string.IsNullOrEmpty(_meta.AppSecret))
        {
            logger.LogWarning("WhatsApp webhook signature not checked: WhatsApp:Meta:AppSecret is not configured");
        }
        else if (!SignatureIsValid(body, Request.Headers["X-Hub-Signature-256"].ToString(), _meta.AppSecret))
        {
            logger.LogWarning("WhatsApp webhook rejected: invalid X-Hub-Signature-256");
            return Problem(Error.Unauthorized("whatsapp.webhook.bad_signature", "Invalid webhook signature."));
        }

        try
        {
            LogEvents(body);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "WhatsApp webhook body is not valid JSON");
            return Problem(Error.Validation("whatsapp.webhook.bad_payload", "Webhook body is not valid JSON."));
        }

        return Ok(new { status = "ok" });
    }

    private void LogEvents(byte[] body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        if (!root.TryGetProperty("entry", out var entries) || entries.ValueKind != JsonValueKind.Array) return;

        foreach (var entry in entries.EnumerateArray())
        {
            if (!entry.TryGetProperty("changes", out var changes) || changes.ValueKind != JsonValueKind.Array) continue;
            foreach (var change in changes.EnumerateArray())
            {
                if (!change.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Object) continue;

                if (value.TryGetProperty("statuses", out var statuses) && statuses.ValueKind == JsonValueKind.Array)
                {
                    foreach (var s in statuses.EnumerateArray())
                    {
                        var errors = s.TryGetProperty("errors", out var e) ? e.GetRawText() : null;
                        if (errors is null)
                            logger.LogInformation("WhatsApp status {Status} for message {MessageId} to {Recipient}",
                                Str(s, "status"), Str(s, "id"), Mask(Str(s, "recipient_id")));
                        else
                            logger.LogWarning("WhatsApp status {Status} for message {MessageId} to {Recipient}: {Errors}",
                                Str(s, "status"), Str(s, "id"), Mask(Str(s, "recipient_id")), errors);
                    }
                }

                if (value.TryGetProperty("messages", out var messages) && messages.ValueKind == JsonValueKind.Array)
                {
                    foreach (var m in messages.EnumerateArray())
                    {
                        // Content is not logged (customer PII).
                        logger.LogInformation("WhatsApp inbound {Type} message {MessageId} from {From}",
                            Str(m, "type"), Str(m, "id"), Mask(Str(m, "from")));
                    }
                }
            }
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string Mask(string? number) =>
        string.IsNullOrEmpty(number) ? "?" : number.Length <= 4 ? "****" : new string('*', number.Length - 4) + number[^4..];

    private static bool SignatureIsValid(byte[] body, string header, string appSecret)
    {
        const string prefix = "sha256=";
        if (!header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;

        byte[] expected;
        try { expected = Convert.FromHexString(header[prefix.Length..]); }
        catch (FormatException) { return false; }

        var actual = HMACSHA256.HashData(Encoding.UTF8.GetBytes(appSecret), body);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static bool FixedTimeEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}

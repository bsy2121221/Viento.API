using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Viento.Services.Infrastructure.Messaging;

/// <summary>
/// Bound from the "Email" section. Hostinger mail (admin@vientobazar.com) is plain SMTP, there is no API key:
/// Host smtp.hostinger.com, Port 465 (SSL) or 587 (STARTTLS), Username = the full mailbox address, Password = the
/// mailbox password (set it as an environment variable / host secret, e.g. Email__Smtp__Password, not in git).
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary>"Console" (development: the email is written to the log) or "Smtp".</summary>
    public string Provider { get; set; } = "Console";

    /// <summary>Sender shown to customers. With Hostinger it must be the mailbox you sign in with.</summary>
    public string FromAddress { get; set; } = "admin@vientobazar.com";

    public string FromName { get; set; } = "VIENTO";

    /// <summary>Optional Reply-To (e.g. a support mailbox). Empty = replies go to FromAddress.</summary>
    public string? ReplyTo { get; set; }

    public SmtpSettings Smtp { get; set; } = new();

    public bool IsSmtp => string.Equals(Provider, "Smtp", StringComparison.OrdinalIgnoreCase);
}

public sealed class SmtpSettings
{
    public string Host { get; set; } = "smtp.hostinger.com";

    /// <summary>465 = SSL on connect (Hostinger default), 587 = STARTTLS.</summary>
    public int Port { get; set; } = 465;

    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 20;
}

/// <summary>Sends email through an SMTP server (Hostinger, or any other provider) with MailKit.</summary>
internal sealed class SmtpEmailSender(IOptions<EmailOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private readonly EmailOptions _options = options.Value;

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var smtp = _options.Smtp;
        if (string.IsNullOrWhiteSpace(smtp.Username) || string.IsNullOrWhiteSpace(smtp.Password))
            throw new InvalidOperationException("Email (SMTP) is not configured: set Email:Smtp:Username and Email:Smtp:Password.");

        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(_options.FromName, _options.FromAddress));
        mime.To.Add(MailboxAddress.Parse(message.To));
        if (!string.IsNullOrWhiteSpace(_options.ReplyTo)) mime.ReplyTo.Add(MailboxAddress.Parse(_options.ReplyTo));
        mime.Subject = message.Subject;
        mime.Body = new BodyBuilder
        {
            HtmlBody = EmailLayout.Wrap(message.HtmlBody),
            TextBody = message.TextBody,
        }.ToMessageBody();

        using var client = new SmtpClient { Timeout = Math.Max(5, smtp.TimeoutSeconds) * 1000 };
        var security = smtp.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        await client.ConnectAsync(smtp.Host, smtp.Port, security, cancellationToken);
        await client.AuthenticateAsync(smtp.Username, smtp.Password, cancellationToken);
        await client.SendAsync(mime, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);

        logger.LogInformation("Email \"{Subject}\" sent to {To}.", message.Subject, Mask(message.To));
    }

    private static string Mask(string address)
    {
        var at = address.IndexOf('@');
        return at <= 1 ? "***" : address[..2] + "***" + address[at..];
    }
}

/// <summary>A simple branded wrapper so every email looks the same in Gmail / Outlook.</summary>
internal static class EmailLayout
{
    public static string Wrap(string innerHtml) =>
        innerHtml.Contains("<html", StringComparison.OrdinalIgnoreCase)
            ? innerHtml
            : $"""
              <!doctype html><html><body style="margin:0;background:#f4f6fb;font-family:Segoe UI,Arial,sans-serif;color:#0b1f45">
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0"><tr><td align="center" style="padding:24px 12px">
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:560px;background:#ffffff;border-radius:16px;overflow:hidden">
              <tr><td style="background:#0b1f45;padding:18px 24px;color:#ffffff;font-size:20px;font-weight:800;letter-spacing:1px">VIENTO</td></tr>
              <tr><td style="padding:24px;font-size:15px;line-height:1.6">{innerHtml}</td></tr>
              <tr><td style="padding:16px 24px;background:#f8fafc;color:#64748b;font-size:12px">This email was sent by VIENTO (vientobazar.com).</td></tr>
              </table></td></tr></table></body></html>
              """;
}

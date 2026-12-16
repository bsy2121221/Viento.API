namespace Viento.Services.Infrastructure.Messaging;

public sealed record EmailMessage(string To, string Subject, string HtmlBody, string? TextBody = null);

/// <summary>Sends email. Development uses <see cref="ConsoleEmailSender"/>; production uses <see cref="SmtpEmailSender"/> (Email:Provider = Smtp).</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}

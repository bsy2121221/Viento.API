using Microsoft.Extensions.Logging;

namespace Viento.Services.Infrastructure.Messaging;

/// <summary>Development sender: writes the email to the log instead of sending it.</summary>
internal sealed class ConsoleEmailSender(ILogger<ConsoleEmailSender> logger) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        logger.LogWarning("[DEV EMAIL] To {To}: {Subject}\n{Body}",
            message.To, message.Subject, message.TextBody ?? message.HtmlBody);
        return Task.CompletedTask;
    }
}

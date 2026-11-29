using Microsoft.Extensions.Logging;

namespace Viento.Services.Infrastructure.Messaging;

/// <summary>Development sender: writes the SMS (including OTPs) to the log instead of sending it.</summary>
internal sealed class ConsoleSmsSender(ILogger<ConsoleSmsSender> logger) : ISmsSender
{
    public Task SendAsync(SmsMessage message, CancellationToken cancellationToken = default)
    {
        logger.LogWarning("[DEV SMS] To {Mobile}: {Text} (template {TemplateId})",
            message.MobileE164, message.Text, message.DltTemplateId ?? "-");
        return Task.CompletedTask;
    }
}

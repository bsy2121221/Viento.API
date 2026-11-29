namespace Viento.Services.Infrastructure.Messaging;

/// <param name="MobileE164">Recipient in +91XXXXXXXXXX form.</param>
/// <param name="Text">Final message text (must match the DLT-approved template in production).</param>
/// <param name="DltTemplateId">DLT template id required by Indian SMS gateways. Null in development.</param>
public sealed record SmsMessage(string MobileE164, string Text, string? DltTemplateId = null);

/// <summary>Sends SMS. Development uses <see cref="ConsoleSmsSender"/>; production will use MSG91/2Factor (decision pending).</summary>
public interface ISmsSender
{
    Task SendAsync(SmsMessage message, CancellationToken cancellationToken = default);
}

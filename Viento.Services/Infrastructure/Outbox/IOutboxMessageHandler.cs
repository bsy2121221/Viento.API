using Viento.Models.Outbox;

namespace Viento.Services.Infrastructure.Outbox;

/// <summary>
/// Handles one outbox message type, e.g. "Ordering.OrderPlaced" → send SMS to buyer and seller.
/// Register implementations with services.AddScoped&lt;IOutboxMessageHandler, MyHandler&gt;().
/// Handlers must be idempotent: a message can be delivered more than once after a crash.
/// </summary>
public interface IOutboxMessageHandler
{
    /// <summary>The message type this handler processes. Must match the type passed to IOutboxRepository.EnqueueAsync.</summary>
    string MessageType { get; }

    Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken);
}

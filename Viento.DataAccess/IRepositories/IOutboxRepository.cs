using Viento.Models.Outbox;

namespace Viento.DataAccess.IRepositories;

public interface IOutboxRepository
{
    /// <summary>
    /// Saves an event. Call it inside the same <see cref="Context.IUnitOfWork"/> as the business change,
    /// so the event is stored only if the change commits.
    /// </summary>
    Task<Guid> EnqueueAsync(string type, string payloadJson, CancellationToken cancellationToken = default);

    /// <summary>Claims up to <paramref name="batchSize"/> due messages and locks them for <paramref name="lockSeconds"/>.</summary>
    Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(int batchSize, int lockSeconds, CancellationToken cancellationToken = default);

    Task MarkProcessedAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Records the error and schedules a retry, or marks the message as failed after <paramref name="maxAttempts"/>.</summary>
    Task MarkFailedAsync(long id, string error, int maxAttempts, CancellationToken cancellationToken = default);
}

using Viento.DataAccess.Execution;
using Viento.DataAccess.IRepositories;
using Viento.Models.Outbox;

namespace Viento.DataAccess.Repositories;

internal sealed class OutboxRepository(IStoredProcedureExecutor sp) : IOutboxRepository
{
    public async Task<Guid> EnqueueAsync(string type, string payloadJson, CancellationToken cancellationToken = default)
    {
        var messageId = Guid.NewGuid();
        await sp.ExecuteAsync("[dbo].[usp_Outbox_Enqueue]",
            new { MessageId = messageId, Type = type, Payload = payloadJson },
            cancellationToken);
        return messageId;
    }

    public Task<IReadOnlyList<OutboxMessage>> ClaimPendingAsync(int batchSize, int lockSeconds, CancellationToken cancellationToken = default) =>
        sp.QueryAsync<OutboxMessage>("[dbo].[usp_Outbox_ClaimPending]",
            new { BatchSize = batchSize, LockSeconds = lockSeconds },
            cancellationToken);

    public Task MarkProcessedAsync(long id, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[dbo].[usp_Outbox_MarkProcessed]", new { Id = id }, cancellationToken);

    public Task MarkFailedAsync(long id, string error, int maxAttempts, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[dbo].[usp_Outbox_MarkFailed]",
            new { Id = id, Error = error.Length > 2000 ? error[..2000] : error, MaxAttempts = maxAttempts },
            cancellationToken);
}

using System.Data.Common;

namespace Viento.DataAccess.Context;

/// <summary>
/// Groups several stored procedure calls into one SQL transaction (same module only).
/// Work inside a single procedure should use BEGIN TRAN inside the procedure instead.
/// Work across modules should use the outbox, not a shared transaction.
/// </summary>
/// <example>
/// await _unitOfWork.BeginAsync(ct);
/// try
/// {
///     await _repoA.DoSomethingAsync(..., ct);
///     await _outbox.EnqueueAsync("OrderPlaced", payload, ct);
///     await _unitOfWork.CommitAsync(ct);
/// }
/// catch
/// {
///     await _unitOfWork.RollbackAsync(ct);
///     throw;
/// }
/// </example>
public interface IUnitOfWork : IAsyncDisposable
{
    bool HasActiveTransaction { get; }
    Task BeginAsync(CancellationToken cancellationToken = default);
    Task CommitAsync(CancellationToken cancellationToken = default);
    Task RollbackAsync(CancellationToken cancellationToken = default);
}

/// <summary>The connection and transaction shared by every call in the current request while a unit of work is open.</summary>
internal interface IDbSession
{
    DbConnection? Connection { get; }
    DbTransaction? Transaction { get; }
}

internal sealed class UnitOfWork(IDbContext dbContext) : IUnitOfWork, IDbSession
{
    public DbConnection? Connection { get; private set; }
    public DbTransaction? Transaction { get; private set; }
    public bool HasActiveTransaction => Transaction is not null;

    public async Task BeginAsync(CancellationToken cancellationToken = default)
    {
        if (Transaction is not null) throw new InvalidOperationException("A unit of work is already in progress.");

        Connection = (DbConnection)dbContext.CreateConnection();
        await Connection.OpenAsync(cancellationToken);
        Transaction = await Connection.BeginTransactionAsync(cancellationToken);
    }

    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        if (Transaction is null) throw new InvalidOperationException("No unit of work is in progress.");
        try
        {
            await Transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            await CloseAsync();
        }
    }

    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        if (Transaction is null) return;
        try
        {
            await Transaction.RollbackAsync(cancellationToken);
        }
        finally
        {
            await CloseAsync();
        }
    }

    public ValueTask DisposeAsync() => new(CloseAsync());

    private async Task CloseAsync()
    {
        if (Transaction is not null) await Transaction.DisposeAsync();
        if (Connection is not null) await Connection.DisposeAsync();
        Transaction = null;
        Connection = null;
    }
}

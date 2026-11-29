using Dapper;
using Viento.Models.Common;

namespace Viento.DataAccess.Execution;

/// <summary>
/// The only way repositories talk to SQL Server. Every call is CommandType.StoredProcedure (no inline SQL).
/// If an <see cref="Context.IUnitOfWork"/> is open, calls join its connection and transaction automatically.
/// Business errors thrown by procedures (THROW 50000+) surface as <see cref="BusinessException"/>.
/// </summary>
/// <remarks>
/// Procedure names must be schema-qualified and bracketed, e.g. "[identity].[usp_User_GetById]".
/// "identity" is a reserved word in T-SQL, so the brackets are required there and used everywhere for consistency.
/// </remarks>
public interface IStoredProcedureExecutor
{
    Task<IReadOnlyList<T>> QueryAsync<T>(string procedure, object? parameters = null, CancellationToken cancellationToken = default);

    Task<T?> QuerySingleOrDefaultAsync<T>(string procedure, object? parameters = null, CancellationToken cancellationToken = default);

    Task<T?> ExecuteScalarAsync<T>(string procedure, object? parameters = null, CancellationToken cancellationToken = default);

    /// <summary>Returns the number of affected rows (requires SET NOCOUNT OFF in the procedure to be meaningful).</summary>
    Task<int> ExecuteAsync(string procedure, object? parameters = null, CancellationToken cancellationToken = default);

    /// <summary>Reads several result sets. Read every grid inside <paramref name="map"/>; the reader is closed afterwards.</summary>
    Task<TResult> QueryMultipleAsync<TResult>(
        string procedure,
        object? parameters,
        Func<SqlMapper.GridReader, Task<TResult>> map,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// For list procedures that return two result sets: the rows, then a single TotalCount.
    /// The procedure must accept @PageNumber and @PageSize (and usually @SortBy, @SortDir).
    /// </summary>
    Task<PagedResult<T>> QueryPagedAsync<T>(
        string procedure,
        object parameters,
        PagedRequest paging,
        CancellationToken cancellationToken = default);
}

using System.Data;
using System.Data.Common;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Viento.DataAccess.Context;
using Viento.Models.Common;

namespace Viento.DataAccess.Execution;

internal sealed partial class StoredProcedureExecutor(
    IDbContext dbContext,
    IDbSession session,
    IOptions<DatabaseOptions> options) : IStoredProcedureExecutor
{
    private readonly int _timeout = options.Value.CommandTimeoutSeconds;

    public Task<IReadOnlyList<T>> QueryAsync<T>(string procedure, object? parameters = null, CancellationToken cancellationToken = default) =>
        RunAsync<IReadOnlyList<T>>(procedure, parameters, cancellationToken,
            async (connection, command) => (await connection.QueryAsync<T>(command)).AsList());

    public Task<T?> QuerySingleOrDefaultAsync<T>(string procedure, object? parameters = null, CancellationToken cancellationToken = default) =>
        RunAsync(procedure, parameters, cancellationToken,
            (connection, command) => connection.QueryFirstOrDefaultAsync<T?>(command));

    public Task<T?> ExecuteScalarAsync<T>(string procedure, object? parameters = null, CancellationToken cancellationToken = default) =>
        RunAsync(procedure, parameters, cancellationToken,
            (connection, command) => connection.ExecuteScalarAsync<T?>(command));

    public Task<int> ExecuteAsync(string procedure, object? parameters = null, CancellationToken cancellationToken = default) =>
        RunAsync(procedure, parameters, cancellationToken,
            (connection, command) => connection.ExecuteAsync(command));

    public Task<TResult> QueryMultipleAsync<TResult>(
        string procedure,
        object? parameters,
        Func<SqlMapper.GridReader, Task<TResult>> map,
        CancellationToken cancellationToken = default) =>
        RunAsync(procedure, parameters, cancellationToken, async (connection, command) =>
        {
            await using var grid = await connection.QueryMultipleAsync(command);
            return await map(grid);
        });

    public Task<PagedResult<T>> QueryPagedAsync<T>(
        string procedure,
        object parameters,
        PagedRequest paging,
        CancellationToken cancellationToken = default) =>
        QueryMultipleAsync(procedure, parameters, async grid =>
        {
            var rows = (await grid.ReadAsync<T>()).AsList();
            var total = await grid.ReadSingleOrDefaultAsync<int>();
            return new PagedResult<T>(rows, total, paging.PageNumber, paging.PageSize);
        }, cancellationToken);

    private async Task<TResult> RunAsync<TResult>(
        string procedure,
        object? parameters,
        CancellationToken cancellationToken,
        Func<DbConnection, CommandDefinition, Task<TResult>> operation)
    {
        if (!ProcedureName().IsMatch(procedure))
            throw new ArgumentException($"'{procedure}' is not a valid procedure name. Use \"[schema].[usp_Entity_Action]\".", nameof(procedure));

        var command = new CommandDefinition(
            procedure,
            parameters,
            session.Transaction,
            _timeout,
            CommandType.StoredProcedure,
            cancellationToken: cancellationToken);

        try
        {
            if (session.Connection is not null)
                return await operation(session.Connection, command);

            await using var connection = (DbConnection)dbContext.CreateConnection();
            await connection.OpenAsync(cancellationToken);
            return await operation(connection, command);
        }
        catch (SqlException ex) when (SqlErrorMapper.TryMap(ex, out var error))
        {
            throw new BusinessException(error, ex);
        }
    }

    // [schema].[name] or schema.name, letters/digits/underscore only.
    [GeneratedRegex(@"^\[?[A-Za-z_][A-Za-z0-9_]*\]?\.\[?[A-Za-z_][A-Za-z0-9_]*\]?$")]
    private static partial Regex ProcedureName();
}

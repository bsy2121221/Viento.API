using Viento.DataAccess.Execution;
using Viento.DataAccess.IRepositories;
using Viento.Models.Diagnostics;

namespace Viento.DataAccess.Repositories;

internal sealed class SystemRepository(IStoredProcedureExecutor sp) : ISystemRepository
{
    public Task<DatabasePingResult?> PingAsync(CancellationToken cancellationToken = default) =>
        sp.QuerySingleOrDefaultAsync<DatabasePingResult>("[dbo].[usp_System_Ping]", cancellationToken: cancellationToken);

    public Task ThrowTestAsync(int errorNumber, string message, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[dbo].[usp_System_ThrowTest]", new { ErrorNumber = errorNumber, Message = message }, cancellationToken);
}

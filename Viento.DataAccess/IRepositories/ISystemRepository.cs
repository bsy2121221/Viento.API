using Viento.Models.Diagnostics;

namespace Viento.DataAccess.IRepositories;

public interface ISystemRepository
{
    /// <summary>Calls dbo.usp_System_Ping. Used to prove the Dapper → stored procedure round trip.</summary>
    Task<DatabasePingResult?> PingAsync(CancellationToken cancellationToken = default);

    /// <summary>Calls dbo.usp_System_ThrowTest, which raises the given error number. Development only, to test error mapping.</summary>
    Task ThrowTestAsync(int errorNumber, string message, CancellationToken cancellationToken = default);
}

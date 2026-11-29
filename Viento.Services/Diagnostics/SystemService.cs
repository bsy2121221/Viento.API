using Viento.DataAccess.IRepositories;
using Viento.Models.Common;
using Viento.Models.Diagnostics;

namespace Viento.Services.Diagnostics;

public interface ISystemService
{
    Task<Result<DatabasePingResult>> PingDatabaseAsync(CancellationToken cancellationToken = default);

    /// <summary>Raises a SQL error through a stored procedure to prove THROW → Error → ProblemDetails mapping.</summary>
    Task ThrowTestAsync(int errorNumber, string message, CancellationToken cancellationToken = default);
}

internal sealed class SystemService(ISystemRepository repository) : ISystemService
{
    public async Task<Result<DatabasePingResult>> PingDatabaseAsync(CancellationToken cancellationToken = default)
    {
        var result = await repository.PingAsync(cancellationToken);
        return result is null
            ? Error.Failure("System.PingEmpty", "dbo.usp_System_Ping returned no row.")
            : result;
    }

    public Task ThrowTestAsync(int errorNumber, string message, CancellationToken cancellationToken = default)
    {
        if (errorNumber is < 50000 or > 99999)
            throw new BusinessException(Error.Validation("System.InvalidErrorNumber", "Error number must be between 50000 and 99999."));
        return repository.ThrowTestAsync(errorNumber, message, cancellationToken);
    }
}

using System.Data.Common;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Viento.DataAccess.Context;

namespace Viento.API.Extensions;

/// <summary>Healthy when a SQL connection can be opened. Does not depend on any table or procedure existing.</summary>
internal sealed class SqlServerHealthCheck(IDbContext dbContext) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = (DbConnection)dbContext.CreateConnection();
            await connection.OpenAsync(cancellationToken);
            return HealthCheckResult.Healthy($"Connected to {connection.Database}.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Cannot connect to SQL Server.", ex);
        }
    }
}

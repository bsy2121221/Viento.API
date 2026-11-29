namespace Viento.Models.Diagnostics;

/// <summary>Returned by dbo.usp_System_Ping. Proves the API → Dapper → stored procedure path works.</summary>
public sealed class DatabasePingResult
{
    public DateTime ServerTimeUtc { get; init; }
    public string DatabaseName { get; init; } = string.Empty;
    public string ServerName { get; init; } = string.Empty;
    public string SqlVersion { get; init; } = string.Empty;
}

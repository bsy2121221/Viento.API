namespace Viento.DataAccess.Context;

/// <summary>Bound from the "Database" section of appsettings.json.</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>Default timeout for every stored procedure call.</summary>
    public int CommandTimeoutSeconds { get; set; } = 30;
}

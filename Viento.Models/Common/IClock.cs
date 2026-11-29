namespace Viento.Models.Common;

/// <summary>Use this instead of DateTime.UtcNow so time can be controlled in tests.</summary>
public interface IClock
{
    DateTime UtcNow { get; }
}

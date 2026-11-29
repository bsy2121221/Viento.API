namespace Viento.Auth.CurrentUser;

/// <summary>
/// The signed-in user for the current request, read from the JWT.
/// Services use this to scope data (e.g. a seller only sees their own orders). Never trust an id sent in the request body.
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    long? UserId { get; }
    string? Mobile { get; }
    long? SellerId { get; }
    IReadOnlyCollection<string> Roles { get; }
    bool IsInRole(string role);
    bool HasPermission(string permission);

    /// <summary>Same as <see cref="UserId"/> but throws if the request is anonymous. Use in [Authorize] endpoints.</summary>
    long RequiredUserId { get; }
}

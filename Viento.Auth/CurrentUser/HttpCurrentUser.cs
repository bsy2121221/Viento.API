using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Viento.Auth.Authorization;

namespace Viento.Auth.CurrentUser;

internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public long? UserId => ReadLong(VientoClaims.UserId);

    public string? Mobile => Principal?.FindFirstValue(VientoClaims.Mobile);

    public long? SellerId => ReadLong(VientoClaims.SellerId);

    public IReadOnlyCollection<string> Roles =>
        Principal?.FindAll(ClaimTypes.Role).Select(c => c.Value).ToArray() ?? [];

    public bool IsInRole(string role) => Principal?.IsInRole(role) == true;

    public bool HasPermission(string permission) =>
        Principal?.HasClaim(VientoClaims.Permission, permission) == true;

    public long RequiredUserId =>
        UserId ?? throw new UnauthorizedAccessException("The request is not authenticated.");

    private long? ReadLong(string claimType) =>
        long.TryParse(Principal?.FindFirstValue(claimType), out var value) ? value : null;
}

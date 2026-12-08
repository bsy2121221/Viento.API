using System.Text.Json;
using Microsoft.AspNetCore.Routing.Patterns;
using Viento.API.Common;
using Viento.Auth.CurrentUser;
using Viento.Auth.Security;
using Viento.Models.Audit;
using Viento.Models.Common;
using Viento.Services.Finance;

namespace Viento.API.Middleware;

/// <summary>
/// Writes one audit.AuditLog entry for every admin request that can change data (POST, PUT, PATCH, DELETE under
/// /api/v1/admin), including refused ones (401/403/4xx), with the route template, the route values and the query
/// string. Request bodies are never stored (they can hold bank details); finance actions add their own entries with
/// the old and new values. A failure to write the audit entry is logged and never breaks the request.
/// </summary>
public sealed class AdminAuditMiddleware(RequestDelegate next, ILogger<AdminAuditMiddleware> logger)
{
    private static readonly PathString AdminPrefix = new("/" + ApiRoutes.V1 + "/admin");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task InvokeAsync(HttpContext context, ICurrentUser currentUser, IAuditService audit, ISecureHasher hasher)
    {
        if (!IsAudited(context.Request))
        {
            await next(context);
            return;
        }

        int? status = null;
        try
        {
            await next(context);
            status = context.Response.StatusCode;
        }
        catch (BusinessException ex)
        {
            status = ErrorHttpMapper.StatusCode(ex.Error.Type);
            throw;
        }
        catch
        {
            status = StatusCodes.Status500InternalServerError;
            throw;
        }
        finally
        {
            await WriteAsync(context, currentUser, audit, hasher, status);
        }
    }

    private static bool IsAudited(HttpRequest request) =>
        request.Path.StartsWithSegments(AdminPrefix, StringComparison.OrdinalIgnoreCase)
        && !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) && !HttpMethods.IsOptions(request.Method);

    private async Task WriteAsync(HttpContext context, ICurrentUser currentUser, IAuditService audit, ISecureHasher hasher, int? status)
    {
        try
        {
            var request = context.Request;
            var template = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
            var path = template ?? request.Path.Value ?? string.Empty;
            if (path.StartsWith(ApiRoutes.V1 + "/", StringComparison.OrdinalIgnoreCase)) path = path[(ApiRoutes.V1.Length + 1)..];
            else if (path.StartsWith("/" + ApiRoutes.V1 + "/", StringComparison.OrdinalIgnoreCase)) path = path[(ApiRoutes.V1.Length + 2)..];

            // "admin/settlements/{id:long}/mark-paid" -> entity "settlements"
            var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var entityType = segments.Length > 1 ? segments[1].ToLowerInvariant() : null;

            var routeValues = request.RouteValues
                .Where(kv => kv.Key is not "controller" and not "action" && kv.Value is not null)
                .ToDictionary(kv => kv.Key, kv => kv.Value?.ToString());
            var entityId = routeValues.Values.FirstOrDefault();
            var query = request.Query.ToDictionary(q => q.Key, q => q.Value.ToString());

            var values = routeValues.Count == 0 && query.Count == 0
                ? null
                : JsonSerializer.Serialize(new { route = routeValues, query }, Json);
            var ip = context.Connection.RemoteIpAddress?.ToString();

            await audit.WriteAsync(new AuditWrite(
                currentUser.UserId,
                null,
                $"{request.Method} {path}",
                entityType,
                entityId,
                null,
                values,
                status,
                context.Items[CorrelationIdMiddleware.ItemKey] as string,
                ip is null ? null : hasher.Hash("ip", ip)), CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not write the audit entry for {Method} {Path}.", context.Request.Method, context.Request.Path);
        }
    }
}

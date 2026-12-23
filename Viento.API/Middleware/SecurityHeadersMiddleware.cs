namespace Viento.API.Middleware;

/// <summary>
/// Phase 8 hardening: standard OWASP response headers on every API response (JSON, files, uploaded images).
/// Turn off with SecurityHeaders:Enabled = false. Headers a controller already set are left untouched.
/// </summary>
/// <remarks>
/// No Content-Security-Policy or Cross-Origin-Resource-Policy on purpose: the storefront on another domain
/// loads product images straight from this API, and a strict CORP would block them.
/// </remarks>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.TryAdd("X-Content-Type-Options", "nosniff");          // never guess a file's type
            headers.TryAdd("X-Frame-Options", "DENY");                     // API responses are never framed
            headers.TryAdd("Referrer-Policy", "no-referrer");
            headers.TryAdd("X-Permitted-Cross-Domain-Policies", "none");
            headers.Remove("X-Powered-By");                               // added by IIS on some hosts
            return Task.CompletedTask;
        });

        return next(context);
    }
}

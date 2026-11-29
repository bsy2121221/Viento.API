using System.Text.RegularExpressions;
using Serilog.Context;

namespace Viento.API.Middleware;

/// <summary>
/// Reads X-Correlation-ID from the request (or creates one), returns it in the response, and adds it to every log line.
/// The frontend shows it in error messages so a user's report can be matched to the server logs.
/// </summary>
public sealed partial class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-ID";
    public const string ItemKey = "CorrelationId";

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[HeaderName].ToString();
        var correlationId = SafeId().IsMatch(incoming) ? incoming : Guid.NewGuid().ToString("N");

        context.Items[ItemKey] = correlationId;
        context.TraceIdentifier = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (LogContext.PushProperty(ItemKey, correlationId))
        {
            await next(context);
        }
    }

    // Accept only short, simple ids from clients so the header cannot be used to inject into logs.
    [GeneratedRegex(@"^[A-Za-z0-9\-]{8,64}$")]
    private static partial Regex SafeId();
}

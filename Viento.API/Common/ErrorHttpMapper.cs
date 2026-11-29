using Microsoft.AspNetCore.Mvc;
using Viento.Models.Common;

namespace Viento.API.Common;

/// <summary>Turns an <see cref="Error"/> into an RFC 7807 ProblemDetails. Used by controllers and the global exception handler.</summary>
public static class ErrorHttpMapper
{
    public static int StatusCode(ErrorType type) => type switch
    {
        ErrorType.Validation => StatusCodes.Status400BadRequest,
        ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
        ErrorType.Forbidden => StatusCodes.Status403Forbidden,
        ErrorType.NotFound => StatusCodes.Status404NotFound,
        ErrorType.Conflict => StatusCodes.Status409Conflict,
        ErrorType.TooManyRequests => StatusCodes.Status429TooManyRequests,
        _ => StatusCodes.Status500InternalServerError,
    };

    public static ProblemDetails ToProblemDetails(Error error, HttpContext context)
    {
        var status = StatusCode(error.Type);
        var problem = new ProblemDetails
        {
            Status = status,
            Title = Title(status),
            Detail = error.Message,
            Instance = context.Request.Path,
        };
        problem.Extensions["code"] = error.Code;
        problem.Extensions["correlationId"] = context.TraceIdentifier;
        return problem;
    }

    private static string Title(int status) => status switch
    {
        400 => "Validation failed",
        401 => "Unauthorized",
        403 => "Forbidden",
        404 => "Not found",
        409 => "Conflict",
        429 => "Too many requests",
        _ => "Server error",
    };
}

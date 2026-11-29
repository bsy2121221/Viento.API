using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Models.Common;

namespace Viento.API.Middleware;

/// <summary>
/// Last line of defence: every unhandled exception becomes a ProblemDetails response.
/// Business errors (THROW 50000+ in procedures) keep their status and code; anything else is a 500 with no internals leaked.
/// </summary>
public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    IHostEnvironment environment,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        ProblemDetails problem;

        switch (exception)
        {
            case BusinessException business:
                logger.LogInformation("Business error {Code}: {Message}", business.Error.Code, business.Error.Message);
                problem = ErrorHttpMapper.ToProblemDetails(business.Error, context);
                break;

            case UnauthorizedAccessException:
                problem = ErrorHttpMapper.ToProblemDetails(
                    Error.Unauthorized("Auth.Unauthorized", "Please sign in to continue."), context);
                break;

            case OperationCanceledException when context.RequestAborted.IsCancellationRequested:
                // The client went away; nothing useful to send.
                context.Response.StatusCode = 499;
                return true;

            default:
                logger.LogError(exception, "Unhandled exception on {Method} {Path}", context.Request.Method, context.Request.Path);
                problem = ErrorHttpMapper.ToProblemDetails(
                    Error.Failure("Server.Unexpected", environment.IsDevelopment()
                        ? exception.Message
                        : "Something went wrong on our side. Please try again."), context);
                if (environment.IsDevelopment()) problem.Extensions["exception"] = exception.ToString();
                break;
        }

        context.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = problem,
            Exception = exception,
        });
    }
}

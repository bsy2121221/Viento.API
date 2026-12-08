using Microsoft.AspNetCore.Mvc;
using Viento.Models.Common;

namespace Viento.API.Common;

/// <summary>
/// Base class for every API controller. Services return <see cref="Result"/>; controllers return
/// <c>FromResult(...)</c> so success and failure always have the same response shape.
/// </summary>
[ApiController]
[Produces("application/json")]
public abstract class ApiControllerBase : ControllerBase
{
    /// <summary>200 OK with the value, or ProblemDetails.</summary>
    protected IActionResult FromResult<T>(Result<T> result) =>
        result.IsSuccess ? Ok(result.Value) : Problem(result.Error);

    /// <summary>204 No Content, or ProblemDetails.</summary>
    protected IActionResult FromResult(Result result) =>
        result.IsSuccess ? NoContent() : Problem(result.Error);

    /// <summary>201 Created with a Location header, or ProblemDetails.</summary>
    protected IActionResult CreatedFromResult<T>(Result<T> result, string actionName, Func<T, object> routeValues) =>
        result.IsSuccess ? CreatedAtAction(actionName, routeValues(result.Value), result.Value) : Problem(result.Error);

    /// <summary>A file download (report, statement), or ProblemDetails.</summary>
    protected IActionResult FromFile(Result<Viento.Models.Sellers.FileDownload> file) =>
        file.IsSuccess ? File(file.Value.Content, file.Value.ContentType, file.Value.FileName) : Problem(file.Error);

    protected ObjectResult Problem(Error error)
    {
        var problem = ErrorHttpMapper.ToProblemDetails(error, HttpContext);
        return new ObjectResult(problem) { StatusCode = problem.Status, ContentTypes = { "application/problem+json" } };
    }
}

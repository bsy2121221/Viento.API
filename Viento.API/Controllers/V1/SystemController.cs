using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Models.Diagnostics;
using Viento.Services.Diagnostics;

namespace Viento.API.Controllers.V1;

/// <summary>System checks that go through the full stack: controller → service → repository → Dapper → stored procedure.</summary>
[Route(ApiRoutes.V1 + "/system")]
public sealed class SystemController(ISystemService systemService, IWebHostEnvironment environment) : ApiControllerBase
{
    /// <summary>API version and environment. Does not touch the database.</summary>
    [HttpGet("info")]
    public IActionResult Info() => Ok(new
    {
        name = "VIENTO Marketplace API",
        version = typeof(SystemController).Assembly.GetName().Version?.ToString(),
        environment = environment.EnvironmentName,
        serverTimeUtc = DateTime.UtcNow,
    });

    /// <summary>Calls dbo.usp_System_Ping. Run the Phase 0 database script first.</summary>
    [HttpGet("ping-db")]
    [ProducesResponseType<DatabasePingResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> PingDatabase(CancellationToken cancellationToken) =>
        FromResult(await systemService.PingDatabaseAsync(cancellationToken));
}

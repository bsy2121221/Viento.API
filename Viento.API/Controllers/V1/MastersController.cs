using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Models.People;
using Viento.Services.People;

namespace Viento.API.Controllers.V1;

/// <summary>Public reference data used by address forms.</summary>
[Route(ApiRoutes.V1)]
[AllowAnonymous]
public sealed class MastersController(IMasterDataService masters) : ApiControllerBase
{
    [HttpGet("masters/countries")]
    [ResponseCache(Duration = 3600)]
    [ProducesResponseType<IReadOnlyList<Country>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Countries(CancellationToken cancellationToken) =>
        Ok(await masters.GetCountriesAsync(cancellationToken));

    /// <summary>States and union territories (India when countryId is omitted).</summary>
    [HttpGet("masters/states")]
    [ResponseCache(Duration = 3600, Location = ResponseCacheLocation.Any)]
    [ProducesResponseType<IReadOnlyList<State>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> States([FromQuery] short? countryId, CancellationToken cancellationToken) =>
        Ok(await masters.GetStatesAsync(countryId, cancellationToken));

    /// <summary>City, district and state for a PIN code, for address auto-fill. 404 if the PIN is not in the master yet.</summary>
    [HttpGet("pincodes/{pincode}")]
    [ProducesResponseType<PincodeInfo>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Pincode(string pincode, CancellationToken cancellationToken) =>
        FromResult(await masters.GetPincodeAsync(pincode, cancellationToken));
}

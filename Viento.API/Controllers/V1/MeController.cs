using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.CurrentUser;
using Viento.Models.People;
using Viento.Services.People;

namespace Viento.API.Controllers.V1;

/// <summary>The signed-in user's own profile and address book. The user always comes from the token.</summary>
[Route(ApiRoutes.V1 + "/me")]
[Authorize]
public sealed class MeController(ICurrentUser currentUser, IProfileService profiles, IAddressService addresses) : ApiControllerBase
{
    /// <summary>Profile details (name, email, gender, date of birth).</summary>
    [HttpGet("profile")]
    [ProducesResponseType<ProfileResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetProfile(CancellationToken cancellationToken) =>
        FromResult(await profiles.GetAsync(currentUser.RequiredUserId, cancellationToken));

    /// <summary>Saves profile details. Send <c>rowVersion</c> from the last GET to avoid overwriting a change made elsewhere.</summary>
    [HttpPut("profile")]
    [ProducesResponseType<ProfileResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileRequest request, CancellationToken cancellationToken) =>
        FromResult(await profiles.UpdateAsync(currentUser.RequiredUserId, request, cancellationToken));

    /// <summary>Saved addresses, default first.</summary>
    [HttpGet("addresses")]
    [ProducesResponseType<IReadOnlyList<AddressResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ListAddresses(CancellationToken cancellationToken) =>
        FromResult(await addresses.ListAsync(currentUser.RequiredUserId, cancellationToken));

    [HttpGet("addresses/{id:long}")]
    [ProducesResponseType<AddressResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAddress(long id, CancellationToken cancellationToken) =>
        FromResult(await addresses.GetAsync(currentUser.RequiredUserId, id, cancellationToken));

    /// <summary>Adds an address. The first address becomes the default automatically.</summary>
    [HttpPost("addresses")]
    [ProducesResponseType<AddressResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateAddress([FromBody] SaveAddressRequest request, CancellationToken cancellationToken) =>
        CreatedFromResult(await addresses.CreateAsync(currentUser.RequiredUserId, request, cancellationToken),
            nameof(GetAddress), a => new { id = a.Id });

    [HttpPut("addresses/{id:long}")]
    [ProducesResponseType<AddressResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateAddress(long id, [FromBody] SaveAddressRequest request, CancellationToken cancellationToken) =>
        FromResult(await addresses.UpdateAsync(currentUser.RequiredUserId, id, request, cancellationToken));

    /// <summary>Removes an address. If it was the default, the most recent remaining address becomes the default.</summary>
    [HttpDelete("addresses/{id:long}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteAddress(long id, CancellationToken cancellationToken) =>
        FromResult(await addresses.DeleteAsync(currentUser.RequiredUserId, id, cancellationToken));

    /// <summary>Makes this the default address. Returns the updated address list.</summary>
    [HttpPost("addresses/{id:long}/default")]
    [ProducesResponseType<IReadOnlyList<AddressResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SetDefaultAddress(long id, CancellationToken cancellationToken) =>
        FromResult(await addresses.SetDefaultAsync(currentUser.RequiredUserId, id, cancellationToken));
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Models.Identity;
using Viento.Services.Identity;

namespace Viento.API.Controllers.V1.Admin;

/// <summary>Admin account management. SuperAdmin only.</summary>
[Route(ApiRoutes.V1 + "/admin/admins")]
[Authorize(Policy = Policies.SuperAdmin)]
public sealed class AdminAccountsController(IAdminAccountService admins, ICurrentUser currentUser) : ApiControllerBase
{
    /// <summary>Creates an Admin or SuperAdmin. They sign in with this email + password and an OTP sent to this mobile.</summary>
    [HttpPost]
    [ProducesResponseType<CreatedAdminResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] CreateAdminRequest request, CancellationToken cancellationToken) =>
        FromResult(await admins.CreateAdminAsync(request, currentUser.RequiredUserId, cancellationToken));
}

using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Viento.API.Common;
using Viento.Auth.Authorization;
using Viento.Auth.CurrentUser;
using Viento.Auth.Tokens;
using Viento.Models.Common;
using Viento.Services.Diagnostics;
using Viento.Services.Infrastructure.Messaging;

namespace Viento.API.Controllers.V1;

/// <summary>
/// Development-only helpers for testing the Phase 0 plumbing from Swagger. Every endpoint returns 404 outside Development.
/// Real login (OTP) arrives in Phase 1.
/// </summary>
[Route(ApiRoutes.V1 + "/dev")]
[DevelopmentOnly]
public sealed class DevController(
    ITokenService tokenService,
    ICurrentUser currentUser,
    ISystemService systemService,
    ISmsSender smsSender) : ApiControllerBase
{
    public sealed record DevTokenRequest(
        [Range(1, int.MaxValue)] long UserId,
        string? Mobile,
        [MinLength(1)] string[] Roles);

    /// <summary>Issues a test access token. Use it with the Authorize button in Swagger.</summary>
    /// <remarks>Example: { "userId": 1, "mobile": "9876543210", "roles": ["Admin"] }. Roles: Customer, Seller, Admin, SuperAdmin.</remarks>
    [HttpPost("token")]
    [AllowAnonymous]
    public IActionResult IssueToken([FromBody] DevTokenRequest request)
    {
        var mobile = PhoneNumber.TryParse(request.Mobile, out var phone) ? phone.E164 : null;
        var token = tokenService.CreateAccessToken(new TokenSubject(request.UserId, mobile, request.Roles));
        return Ok(new { accessToken = token.Token, expiresAtUtc = token.ExpiresAtUtc });
    }

    /// <summary>Shows what ICurrentUser reads from your token.</summary>
    [HttpGet("me")]
    [Authorize]
    public IActionResult Me() => Ok(new
    {
        currentUser.UserId,
        currentUser.Mobile,
        currentUser.SellerId,
        currentUser.Roles,
    });

    /// <summary>Only succeeds with a token that has the Admin or SuperAdmin role.</summary>
    [HttpGet("admin-only")]
    [Authorize(Policy = Policies.Admin)]
    public IActionResult AdminOnly() => Ok(new { message = "You are an admin." });

    /// <summary>Calls dbo.usp_System_ThrowTest to check THROW → ProblemDetails mapping.</summary>
    /// <remarks>
    /// 51404 → 404, 57409 → 409, 51400 → 400, 51429 → 429. Use "Code|Message" to set the error code,
    /// e.g. "Identity.UserNotFound|User not found."
    /// </remarks>
    [HttpPost("sql-error")]
    public async Task<IActionResult> SqlError(
        [FromQuery] int errorNumber = 51404,
        [FromQuery] string message = "Identity.UserNotFound|User not found.",
        CancellationToken cancellationToken = default)
    {
        await systemService.ThrowTestAsync(errorNumber, message, cancellationToken);
        return NoContent();
    }

    /// <summary>Sends a test SMS through the dev sender (it appears in the API console log). Uses the strict OTP rate limit.</summary>
    [HttpPost("sms")]
    [EnableRateLimiting(RateLimitPolicies.Otp)]
    public async Task<IActionResult> Sms([FromQuery] string mobile = "9876543210", CancellationToken cancellationToken = default)
    {
        var phone = PhoneNumber.Create(mobile);
        if (phone.IsFailure) return Problem(phone.Error);

        await smsSender.SendAsync(new SmsMessage(phone.Value.E164, "Your VIENTO test code is 123456."), cancellationToken);
        return Ok(new { sentTo = phone.Value.E164 });
    }
}

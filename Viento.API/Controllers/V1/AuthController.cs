using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Viento.API.Common;
using Viento.Auth.Options;
using Viento.Models.Common;
using Viento.Models.Identity;
using Viento.Services.Identity;

namespace Viento.API.Controllers.V1;

/// <summary>
/// Sign-in for customers (mobile + OTP) and admins (email + password + OTP).
/// The access token is returned in the body; the refresh token only as an httpOnly cookie scoped to /api/v1/auth.
/// </summary>
[Route(ApiRoutes.V1 + "/auth")]
[AllowAnonymous]
public sealed class AuthController(IAuthService auth, IOptions<JwtOptions> jwtOptions) : ApiControllerBase
{
    private readonly JwtOptions _jwt = jwtOptions.Value;

    /// <summary>Customer step 1: sends an OTP to the mobile number (works for both sign-in and sign-up).</summary>
    /// <remarks>In Development the response includes <c>devOtp</c> and the SMS text is written to the API console.</remarks>
    [HttpPost("otp/send")]
    [EnableRateLimiting(RateLimitPolicies.Otp)]
    [ProducesResponseType<OtpChallengeResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> SendOtp([FromBody] SendOtpRequest request, CancellationToken cancellationToken) =>
        FromResult(await auth.SendOtpAsync(request, Client, cancellationToken));

    /// <summary>Customer step 2: verifies the OTP and signs in. A new number gets an account automatically.</summary>
    [HttpPost("otp/verify")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> VerifyOtp([FromBody] VerifyOtpRequest request, CancellationToken cancellationToken) =>
        SignIn(await auth.VerifyOtpAsync(request, Client, cancellationToken));

    /// <summary>Gets a new access token using the refresh cookie (called by the frontend on start-up and when a token expires).</summary>
    /// <remarks>204 when there is no cookie at all (a visitor who never signed in), 401 when the cookie is invalid or expired.</remarks>
    [HttpPost("refresh")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh(CancellationToken cancellationToken)
    {
        var cookie = Request.Cookies[_jwt.RefreshCookieName];
        if (string.IsNullOrEmpty(cookie)) return NoContent();
        return SignIn(await auth.RefreshAsync(cookie, Client, cancellationToken));
    }

    /// <summary>Signs out this device (or every device with <c>allDevices=true</c>) and clears the refresh cookie.</summary>
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout([FromQuery] bool allDevices = false, CancellationToken cancellationToken = default)
    {
        await auth.LogoutAsync(Request.Cookies[_jwt.RefreshCookieName], allDevices, cancellationToken);
        Response.Cookies.Delete(_jwt.RefreshCookieName, CookieOptions(DateTimeOffset.UnixEpoch));
        return NoContent();
    }

    /// <summary>Admin step 1: email + password. Sends an OTP to the admin's registered mobile.</summary>
    [HttpPost("admin/login")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    [ProducesResponseType<OtpChallengeResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AdminLogin([FromBody] AdminLoginRequest request, CancellationToken cancellationToken) =>
        FromResult(await auth.AdminLoginAsync(request, Client, cancellationToken));

    /// <summary>Admin step 2: the OTP sent to the registered mobile.</summary>
    [HttpPost("admin/login/verify-otp")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> AdminVerifyOtp([FromBody] AdminVerifyOtpRequest request, CancellationToken cancellationToken) =>
        SignIn(await auth.AdminVerifyOtpAsync(request, Client, cancellationToken));

    // ---------------------------------------------------------------------------------------------

    private ClientContext Client => new(HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers.UserAgent.ToString());

    private IActionResult SignIn(Result<AuthSession> result)
    {
        if (result.IsFailure)
        {
            if (result.Error.Type == ErrorType.Unauthorized)
                Response.Cookies.Delete(_jwt.RefreshCookieName, CookieOptions(DateTimeOffset.UnixEpoch));
            return Problem(result.Error);
        }

        var session = result.Value;
        Response.Cookies.Append(_jwt.RefreshCookieName, session.RefreshToken.Token, CookieOptions(session.RefreshToken.ExpiresAtUtc));
        Response.Headers.CacheControl = "no-store";
        return Ok(session.Response);
    }

    private CookieOptions CookieOptions(DateTimeOffset expires) => new()
    {
        HttpOnly = true,
        Secure = _jwt.RefreshCookieSecure,
        SameSite = Enum.TryParse<SameSiteMode>(_jwt.RefreshCookieSameSite, true, out var mode) ? mode : SameSiteMode.Strict,
        Path = _jwt.RefreshCookiePath,
        Expires = expires,
        IsEssential = true,
    };
}

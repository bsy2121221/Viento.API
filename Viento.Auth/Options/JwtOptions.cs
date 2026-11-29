using System.ComponentModel.DataAnnotations;

namespace Viento.Auth.Options;

/// <summary>Bound from the "Jwt" section. In production the SigningKey must come from an environment variable or Key Vault.</summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required] public string Issuer { get; set; } = "viento-api";
    [Required] public string Audience { get; set; } = "viento-web";

    /// <summary>HMAC-SHA256 key, at least 32 characters.</summary>
    [Required, MinLength(32)] public string SigningKey { get; set; } = string.Empty;

    [Range(1, 120)] public int AccessTokenMinutes { get; set; } = 15;
    [Range(1, 90)] public int RefreshTokenDays { get; set; } = 30;

    /// <summary>Name of the httpOnly cookie that carries the refresh token (the browser never reads it).</summary>
    [Required] public string RefreshCookieName { get; set; } = "viento_rt";

    /// <summary>The cookie is only sent to these URLs (the auth endpoints), never to the rest of the API.</summary>
    [Required] public string RefreshCookiePath { get; set; } = "/api/v1/auth";

    /// <summary>Secure flag. Keep true everywhere except plain-http local development.</summary>
    public bool RefreshCookieSecure { get; set; } = true;

    /// <summary>"Strict" when the UI and API share a site (same domain or a reverse proxy); "None" if they are on different sites.</summary>
    public string RefreshCookieSameSite { get; set; } = "Strict";
}

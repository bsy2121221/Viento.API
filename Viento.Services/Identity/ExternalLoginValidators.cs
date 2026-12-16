using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Google.Apis.Auth;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.Models.Identity;

namespace Viento.Services.Identity;

/// <summary>Bound from the "Auth" section: email links and the Facebook secret. The on/off switches and the public
/// Google Client ID / Facebook App ID are admin settings (Admin > Settings > Login &amp; sign-in options).</summary>
public sealed class AccountOptions
{
    public const string SectionName = "Auth";

    /// <summary>How long a password reset link works.</summary>
    public int PasswordResetMinutes { get; set; } = 60;

    /// <summary>How long an email verification link works.</summary>
    public int EmailVerificationHours { get; set; } = 48;

    /// <summary>At most this many reset / verification emails per account per hour (extra requests are ignored silently).</summary>
    public int MaxEmailsPerHour { get; set; } = 5;

    public FacebookAuthOptions Facebook { get; set; } = new();
}

public sealed class FacebookAuthOptions
{
    /// <summary>App Secret from developers.facebook.com > App settings > Basic. Keep it out of git (Auth__Facebook__AppSecret).</summary>
    public string AppSecret { get; set; } = string.Empty;

    public string GraphBaseUrl { get; set; } = "https://graph.facebook.com/";
    public string ApiVersion { get; set; } = "v21.0";
}

/// <summary>Who Google / Facebook says the person is. <see cref="Email"/> is set only when the provider has verified it.</summary>
public sealed record ExternalIdentity(ExternalProvider Provider, string Key, string? Email, string? FirstName, string? LastName);

/// <summary>Checks a Google ID token (signature, issuer, expiry and that it was issued for our Client ID).</summary>
public interface IGoogleTokenValidator
{
    /// <summary>Null when the token is not valid.</summary>
    Task<ExternalIdentity?> ValidateAsync(string idToken, string clientId, CancellationToken cancellationToken = default);
}

internal sealed class GoogleTokenValidator(ILogger<GoogleTokenValidator> logger) : IGoogleTokenValidator
{
    public async Task<ExternalIdentity?> ValidateAsync(string idToken, string clientId, CancellationToken cancellationToken = default)
    {
        try
        {
            var payload = await GoogleJsonWebSignature.ValidateAsync(idToken, new GoogleJsonWebSignature.ValidationSettings
            {
                Audience = [clientId],
                IssuedAtClockTolerance = TimeSpan.FromMinutes(2),
                ExpirationTimeClockTolerance = TimeSpan.FromMinutes(2),
            });
            if (string.IsNullOrWhiteSpace(payload.Subject)) return null;
            var email = payload.EmailVerified && !string.IsNullOrWhiteSpace(payload.Email) ? payload.Email.Trim().ToLowerInvariant() : null;
            return new ExternalIdentity(ExternalProvider.Google, payload.Subject, email, payload.GivenName, payload.FamilyName);
        }
        catch (InvalidJwtException ex)
        {
            logger.LogWarning("Google ID token rejected: {Reason}", ex.Message);
            return null;
        }
    }
}

/// <summary>Checks a Facebook user access token was issued for our app, then reads the user's id, name and email.</summary>
public interface IFacebookTokenValidator
{
    bool IsConfigured { get; }

    /// <summary>Null when the token is not valid for <paramref name="appId"/>.</summary>
    Task<ExternalIdentity?> ValidateAsync(string accessToken, string appId, CancellationToken cancellationToken = default);
}

internal sealed class FacebookTokenValidator(HttpClient http, IOptions<AccountOptions> options, ILogger<FacebookTokenValidator> logger)
    : IFacebookTokenValidator
{
    private readonly FacebookAuthOptions _options = options.Value.Facebook;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.AppSecret);

    public async Task<ExternalIdentity?> ValidateAsync(string accessToken, string appId, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured) return null;
        var version = _options.ApiVersion.Trim('/');
        var appToken = Uri.EscapeDataString($"{appId}|{_options.AppSecret}");

        // 1) The token must belong to OUR app (a token from another app must not sign anyone in here).
        var debug = await GetAsync<DebugTokenResponse>(
            $"{version}/debug_token?input_token={Uri.EscapeDataString(accessToken)}&access_token={appToken}", cancellationToken);
        var data = debug?.Data;
        if (data is null || !data.IsValid || data.AppId != appId || string.IsNullOrWhiteSpace(data.UserId))
        {
            logger.LogWarning("Facebook token rejected (valid={Valid}, app matches={AppMatches}).", data?.IsValid, data?.AppId == appId);
            return null;
        }

        // 2) Profile. appsecret_proof proves the call comes from our server. Facebook only returns confirmed emails.
        var proof = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(_options.AppSecret), Encoding.UTF8.GetBytes(accessToken)))
            .ToLowerInvariant();
        var me = await GetAsync<MeResponse>(
            $"{version}/me?fields=id,first_name,last_name,email&access_token={Uri.EscapeDataString(accessToken)}&appsecret_proof={proof}",
            cancellationToken);
        if (me is null || me.Id != data.UserId) return null;

        var email = string.IsNullOrWhiteSpace(me.Email) ? null : me.Email.Trim().ToLowerInvariant();
        return new ExternalIdentity(ExternalProvider.Facebook, me.Id, email, me.FirstName, me.LastName);
    }

    private async Task<T?> GetAsync<T>(string url, CancellationToken cancellationToken) where T : class
    {
        using var response = await http.GetAsync(url, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            // The error body has no secrets; the URL does, so it is never logged.
            logger.LogWarning("Facebook Graph call failed ({Status}): {Body}", (int)response.StatusCode,
                await response.Content.ReadAsStringAsync(cancellationToken));
            return null;
        }
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
    }

    private sealed class DebugTokenResponse
    {
        [JsonPropertyName("data")] public DebugTokenData? Data { get; init; }
    }

    private sealed class DebugTokenData
    {
        [JsonPropertyName("app_id")] public string? AppId { get; init; }
        [JsonPropertyName("is_valid")] public bool IsValid { get; init; }
        [JsonPropertyName("user_id")] public string? UserId { get; init; }
    }

    private sealed class MeResponse
    {
        [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;
        [JsonPropertyName("first_name")] public string? FirstName { get; init; }
        [JsonPropertyName("last_name")] public string? LastName { get; init; }
        [JsonPropertyName("email")] public string? Email { get; init; }
    }
}

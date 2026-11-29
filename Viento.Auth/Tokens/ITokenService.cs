namespace Viento.Auth.Tokens;

/// <summary>Who the access token is for. Built by the Identity service after OTP / password login.</summary>
public sealed record TokenSubject(
    long UserId,
    string? Mobile,
    IReadOnlyCollection<string> Roles,
    IReadOnlyCollection<string>? Permissions = null,
    long? SellerId = null);

public sealed record AccessToken(string Token, DateTime ExpiresAtUtc);

/// <summary>
/// A new refresh token. <see cref="Token"/> goes to the client (httpOnly cookie) once and is never stored.
/// Only <see cref="TokenHash"/> is saved in [identity].[RefreshTokens].
/// </summary>
public sealed record RefreshToken(string Token, string TokenHash, DateTime ExpiresAtUtc);

public interface ITokenService
{
    AccessToken CreateAccessToken(TokenSubject subject);

    RefreshToken CreateRefreshToken();

    /// <summary>SHA-256 hash (hex) used to look up a refresh token presented by the client.</summary>
    string HashToken(string token);
}

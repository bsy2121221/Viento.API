using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Viento.Auth.Authorization;
using Viento.Auth.Options;
using Viento.Models.Common;

namespace Viento.Auth.Tokens;

internal sealed class JwtTokenService(IOptions<JwtOptions> options, IClock clock) : ITokenService
{
    private readonly JwtOptions _options = options.Value;
    private readonly JsonWebTokenHandler _handler = new();

    public AccessToken CreateAccessToken(TokenSubject subject)
    {
        var now = clock.UtcNow;
        var expires = now.AddMinutes(_options.AccessTokenMinutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, subject.UserId.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(VientoClaims.UserId, subject.UserId.ToString()),
        };
        if (!string.IsNullOrEmpty(subject.Mobile)) claims.Add(new Claim(VientoClaims.Mobile, subject.Mobile));
        if (subject.SellerId is { } sellerId) claims.Add(new Claim(VientoClaims.SellerId, sellerId.ToString()));
        claims.AddRange(subject.Roles.Select(r => new Claim(ClaimTypes.Role, r)));
        if (subject.Permissions is not null)
            claims.AddRange(subject.Permissions.Select(p => new Claim(VientoClaims.Permission, p)));

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = now,
            IssuedAt = now,
            Expires = expires,
            SigningCredentials = new SigningCredentials(SigningKey(_options), SecurityAlgorithms.HmacSha256),
        };

        return new AccessToken(_handler.CreateToken(descriptor), expires);
    }

    public RefreshToken CreateRefreshToken()
    {
        var token = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(64));
        return new RefreshToken(token, HashToken(token), clock.UtcNow.AddDays(_options.RefreshTokenDays));
    }

    public string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    internal static SymmetricSecurityKey SigningKey(JwtOptions options) =>
        new(Encoding.UTF8.GetBytes(options.SigningKey));
}

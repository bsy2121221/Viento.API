using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Viento.Auth.Security;

/// <summary>Bound from the "Security" section. In production HmacKey must come from an environment variable or Key Vault.</summary>
public sealed class SecurityOptions
{
    public const string SectionName = "Security";

    /// <summary>Secret for HMAC-SHA256 hashes of OTPs and IP addresses. At least 32 characters.</summary>
    [Required, MinLength(32)]
    public string HmacKey { get; set; } = string.Empty;

    /// <summary>BCrypt work factor for admin passwords.</summary>
    [Range(10, 15)]
    public int PasswordWorkFactor { get; set; } = 12;
}

/// <summary>Keyed one-way hashes (HMAC-SHA256, hex). Used where the value must be matched later but never stored in clear text.</summary>
public interface ISecureHasher
{
    /// <param name="purpose">Domain separator, e.g. "otp" or "ip", so the same input gives different hashes per use.</param>
    string Hash(string purpose, string value);

    /// <summary>Constant-time comparison of two hex hashes.</summary>
    bool Equal(string hashA, string hashB);
}

internal sealed class HmacSecureHasher(IOptions<SecurityOptions> options) : ISecureHasher
{
    private readonly byte[] _key = Encoding.UTF8.GetBytes(options.Value.HmacKey);

    public string Hash(string purpose, string value) =>
        Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{purpose}:{value}")));

    public bool Equal(string hashA, string hashB) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hashA), Encoding.ASCII.GetBytes(hashB));
}

/// <summary>Admin passwords (BCrypt). Customers and sellers have no password; they sign in with OTP.</summary>
public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string hash);

    /// <summary>Null if the password is strong enough, otherwise the reason.</summary>
    string? CheckStrength(string password);
}

internal sealed class BcryptPasswordHasher(IOptions<SecurityOptions> options) : IPasswordHasher
{
    // A real BCrypt hash used to spend the same time when the email does not exist (prevents user enumeration by timing).
    private static readonly string DummyHash = BCrypt.Net.BCrypt.HashPassword("dummy-password-for-timing", 12);

    public string Hash(string password) => BCrypt.Net.BCrypt.HashPassword(password, options.Value.PasswordWorkFactor);

    public bool Verify(string password, string hash)
    {
        try
        {
            return BCrypt.Net.BCrypt.Verify(password, string.IsNullOrEmpty(hash) ? DummyHash : hash) && !string.IsNullOrEmpty(hash);
        }
        catch (BCrypt.Net.SaltParseException)
        {
            return false;
        }
    }

    public string? CheckStrength(string password)
    {
        if (password.Length < 10) return "Use at least 10 characters.";
        if (!password.Any(char.IsUpper) || !password.Any(char.IsLower) || !password.Any(char.IsDigit) || password.All(char.IsLetterOrDigit))
            return "Use upper and lower case letters, a number and a symbol.";
        return null;
    }
}

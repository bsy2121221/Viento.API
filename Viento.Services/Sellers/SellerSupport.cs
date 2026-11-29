using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Viento.Auth.Security;

namespace Viento.Services.Sellers;

/// <summary>Bound from the "Sellers" section.</summary>
public sealed class SellerOptions
{
    public const string SectionName = "Sellers";

    /// <summary>Current seller terms version. Changing it does not affect sellers who already accepted an older version.</summary>
    public string TermsVersion { get; set; } = "2026-11";

    /// <summary>Largest KYC document accepted (bytes). Default 5 MB.</summary>
    public long MaxDocumentBytes { get; set; } = 5 * 1024 * 1024;

    /// <summary>Largest store logo accepted (bytes). Default 2 MB.</summary>
    public long MaxLogoBytes { get; set; } = 2 * 1024 * 1024;
}

/// <summary>Format checks for Indian tax and bank identifiers.</summary>
public static partial class SellerFormats
{
    private const string Base36 = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    public static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().Replace(" ", string.Empty).ToUpperInvariant();

    /// <summary>ABCDE1234F</summary>
    public static bool IsPan(string value) => PanRegex().IsMatch(value);

    /// <summary>15 characters: 2-digit state code, PAN, entity number, 'Z', and a check character (mod-36 checksum).</summary>
    public static bool IsGstin(string value)
    {
        if (!GstinRegex().IsMatch(value)) return false;
        var state = int.Parse(value[..2], CultureInfo.InvariantCulture);
        if (state is < 1 or > 38 && state is not 97 and not 99) return false;

        var sum = 0;
        for (var i = 0; i < 14; i++)
        {
            var product = Base36.IndexOf(value[i]) * (i % 2 == 0 ? 1 : 2);
            sum += product / 36 + product % 36;
        }
        return Base36[(36 - sum % 36) % 36] == value[14];
    }

    /// <summary>HDFC0001234 (4 letters, a zero, 6 letters or digits).</summary>
    public static bool IsIfsc(string value) => IfscRegex().IsMatch(value);

    public static bool IsEnrolmentId(string value) => EnrolmentRegex().IsMatch(value);

    public static bool IsSlug(string value) => SlugRegex().IsMatch(value);

    /// <summary>"Jaipur Bandhej House!" → "jaipur-bandhej-house".</summary>
    public static string Slugify(string value)
    {
        var normalised = value.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalised.Length);
        foreach (var c in normalised)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            var lower = char.ToLowerInvariant(c);
            sb.Append(lower is >= 'a' and <= 'z' or >= '0' and <= '9' ? lower : '-');
        }
        var slug = MultiHyphen().Replace(sb.ToString(), "-").Trim('-');
        return slug.Length > 120 ? slug[..120].TrimEnd('-') : slug;
    }

    [GeneratedRegex("^[A-Z]{5}[0-9]{4}[A-Z]$")]
    private static partial Regex PanRegex();

    [GeneratedRegex("^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$")]
    private static partial Regex GstinRegex();

    [GeneratedRegex("^[A-Z]{4}0[A-Z0-9]{6}$")]
    private static partial Regex IfscRegex();

    [GeneratedRegex("^[A-Z0-9]{6,20}$")]
    private static partial Regex EnrolmentRegex();

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]{1,118}[a-z0-9])$")]
    private static partial Regex SlugRegex();

    [GeneratedRegex("-{2,}")]
    private static partial Regex MultiHyphen();
}

/// <summary>Encrypts bank account numbers before they are stored. Only the API holds the keys.</summary>
public interface IBankAccountProtector
{
    string Protect(string accountNumber);
    string Unprotect(string protectedValue);

    /// <summary>Keyed hash used to detect the same account on two sellers without decrypting.</summary>
    string Hash(string accountNumber);
}

/// <remarks>
/// ASP.NET Data Protection. Keys are kept in the folder set by DataProtection:KeysPath (default: the user profile in
/// development). In production the key ring must be persisted and backed up (Azure Blob + Key Vault, or a shared
/// folder): losing it makes stored account numbers unreadable.
/// </remarks>
internal sealed class BankAccountProtector(IDataProtectionProvider provider, ISecureHasher hasher) : IBankAccountProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("Viento.Sellers.BankAccount.v1");

    public string Protect(string accountNumber) => _protector.Protect(accountNumber);

    public string Unprotect(string protectedValue) => _protector.Unprotect(protectedValue);

    public string Hash(string accountNumber) => hasher.Hash("bank-account", accountNumber);
}

/// <summary>Checks uploaded files by their content (magic bytes), never by the name or Content-Type the client sent.</summary>
internal static class UploadInspector
{
    public const string Pdf = "application/pdf";
    public const string Jpeg = "image/jpeg";
    public const string Png = "image/png";
    public const string Webp = "image/webp";

    /// <summary>The real content type, or null when the file is not a PDF/JPEG/PNG/WebP.</summary>
    public static string? Sniff(ReadOnlySpan<byte> head)
    {
        if (head.StartsWith("%PDF-"u8)) return Pdf;
        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF) return Jpeg;
        if (head.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return Png;
        if (head.Length >= 12 && head[..4].SequenceEqual("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8)) return Webp;
        return null;
    }

    public static string Extension(string contentType) => contentType switch
    {
        Pdf => ".pdf",
        Jpeg => ".jpg",
        Png => ".png",
        Webp => ".webp",
        _ => string.Empty,
    };

    /// <summary>Keeps a display name safe for headers and logs: no path, no control characters, at most 100 characters.</summary>
    public static string SafeFileName(string? fileName, string contentType)
    {
        var name = Path.GetFileNameWithoutExtension(fileName ?? string.Empty);
        name = new string(name.Where(c => !char.IsControl(c) && c is not '"' and not '\\' and not '/').ToArray()).Trim();
        if (name.Length == 0) name = "document";
        if (name.Length > 100) name = name[..100];
        return name + Extension(contentType);
    }
}

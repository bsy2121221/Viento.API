using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Viento.Models.Common;

/// <summary>An Indian mobile number in E.164 form (+91XXXXXXXXXX). All mobile numbers are stored in this form.</summary>
public sealed partial record PhoneNumber
{
    private PhoneNumber(string e164) => E164 = e164;

    public string E164 { get; }

    /// <summary>The 10-digit local number, for display.</summary>
    public string National => E164[3..];

    /// <summary>Accepts "9876543210", "09876543210", "+91 98765 43210", "91-9876543210" and so on.</summary>
    public static bool TryParse(string? input, [NotNullWhen(true)] out PhoneNumber? phone)
    {
        phone = null;
        if (string.IsNullOrWhiteSpace(input)) return false;

        var digits = NonDigits().Replace(input, string.Empty);
        if (digits.Length == 12 && digits.StartsWith("91")) digits = digits[2..];
        else if (digits.Length == 11 && digits.StartsWith('0')) digits = digits[1..];

        if (!IndianMobile().IsMatch(digits)) return false;
        phone = new PhoneNumber("+91" + digits);
        return true;
    }

    public static Result<PhoneNumber> Create(string? input) =>
        TryParse(input, out var phone)
            ? phone
            : Error.Validation("Common.InvalidMobile", "Enter a valid 10-digit Indian mobile number.");

    public override string ToString() => E164;

    [GeneratedRegex(@"\D")]
    private static partial Regex NonDigits();

    [GeneratedRegex(@"^[6-9]\d{9}$")]
    private static partial Regex IndianMobile();
}

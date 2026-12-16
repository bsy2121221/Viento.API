using System.ComponentModel.DataAnnotations;
using Viento.Models.Sellers;

namespace Viento.Models.Identity;

public sealed class SendOtpRequest
{
    /// <summary>10-digit Indian mobile number. "+91" / leading 0 / spaces are accepted.</summary>
    [Required, StringLength(20)]
    public string Mobile { get; init; } = string.Empty;

    /// <summary>
    /// customerLogin (shop), sellerSignup (start or continue a seller application; creates the seller account if needed)
    /// or sellerLogin (existing sellers only). changeMobile and adminLogin cannot be requested here.
    /// </summary>
    public OtpPurpose Purpose { get; init; } = OtpPurpose.CustomerLogin;
}

public sealed class VerifyOtpRequest
{
    [Required, StringLength(20)]
    public string Mobile { get; init; } = string.Empty;

    public OtpPurpose Purpose { get; init; } = OtpPurpose.CustomerLogin;

    [Required]
    public Guid RequestId { get; init; }

    [Required, RegularExpression(@"^\d{6}$", ErrorMessage = "Enter the 6-digit OTP.")]
    public string Otp { get; init; } = string.Empty;
}

/// <summary>Returned after an OTP is sent. The same shape is returned whether or not the number is registered.</summary>
public sealed class OtpChallengeResponse
{
    public Guid RequestId { get; init; }
    public DateTime ExpiresAtUtc { get; init; }
    public int ResendAfterSeconds { get; init; }

    /// <summary>e.g. "+91 98XXXXXX10".</summary>
    public string MaskedMobile { get; init; } = string.Empty;

    /// <summary>"sms" or "whatsapp": where the code was sent, so the UI can say so.</summary>
    public string Channel { get; init; } = "sms";

    /// <summary>The OTP itself. Development only (Otp:ExposeOtpInResponse); always null in production.</summary>
    public string? DevOtp { get; init; }
}

public sealed class AdminLoginRequest
{
    [Required, EmailAddress, StringLength(256)]
    public string Email { get; init; } = string.Empty;

    [Required, StringLength(128)]
    public string Password { get; init; } = string.Empty;
}

public sealed class AdminVerifyOtpRequest
{
    [Required]
    public Guid RequestId { get; init; }

    [Required, RegularExpression(@"^\d{6}$", ErrorMessage = "Enter the 6-digit OTP.")]
    public string Otp { get; init; } = string.Empty;
}

/// <summary>The signed-in user as the frontend sees it.</summary>
public sealed class SessionUser
{
    public long Id { get; init; }
    public string Mobile { get; init; } = string.Empty;
    public string? FirstName { get; init; }
    public string? LastName { get; init; }

    /// <summary>"First Last", or the masked mobile number if no name is saved yet.</summary>
    public string DisplayName { get; init; } = string.Empty;

    public string? Email { get; init; }
    public IReadOnlyList<string> Roles { get; init; } = [];
    public IReadOnlyList<string> Permissions { get; init; } = [];

    /// <summary>False until the user has saved at least a first name. The frontend asks for it after the first OTP login.</summary>
    public bool IsProfileComplete { get; init; }

    /// <summary>True when the account has a password (Account > Password shows "Change" instead of "Set").</summary>
    public bool HasPassword { get; init; }

    /// <summary>True when the account has a verified mobile number. Google / Facebook / email accounts start without one.</summary>
    public bool HasMobile { get; init; }

    /// <summary>True only on the sign-in that created the account.</summary>
    public bool IsNewUser { get; init; }

    /// <summary>Set when the user has a seller account (any status).</summary>
    public string? SellerCode { get; init; }

    public SellerStatus? SellerStatus { get; init; }
}

/// <summary>Body of a successful sign-in or refresh. The refresh token itself is sent only as an httpOnly cookie.</summary>
public sealed class AuthResponse
{
    public string AccessToken { get; init; } = string.Empty;
    public DateTime ExpiresAtUtc { get; init; }
    public SessionUser User { get; init; } = new();
}

public sealed class CreateAdminRequest
{
    [Required, EmailAddress, StringLength(256)]
    public string Email { get; init; } = string.Empty;

    [Required, StringLength(20)]
    public string Mobile { get; init; } = string.Empty;

    /// <summary>At least 10 characters with upper case, lower case, a digit and a symbol.</summary>
    [Required, StringLength(128, MinimumLength = 10)]
    public string Password { get; init; } = string.Empty;

    [Required, StringLength(100)]
    public string FirstName { get; init; } = string.Empty;

    [StringLength(100)]
    public string? LastName { get; init; }

    /// <summary>"Admin" (default) or "SuperAdmin".</summary>
    public string Role { get; init; } = "Admin";
}

public sealed record CreatedAdminResponse(long UserId, string Email, string Role);

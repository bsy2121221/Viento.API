using System.ComponentModel.DataAnnotations;

namespace Viento.Models.Identity;

/// <summary>Values match identity.UserLogins.Provider.</summary>
public enum ExternalProvider : byte
{
    Google = 1,
    Facebook = 2,
}

/// <summary>Values match identity.UserTokens.Purpose.</summary>
public enum UserTokenPurpose : byte
{
    PasswordReset = 1,
    EmailVerification = 2,
}

/// <summary>Customer / seller sign-in with a password. Identifier = login email or 10-digit mobile number.</summary>
public sealed class PasswordLoginRequest
{
    [Required, StringLength(256)]
    public string Identifier { get; init; } = string.Empty;

    [Required, StringLength(128)]
    public string Password { get; init; } = string.Empty;
}

/// <summary>Email sign-up. A verification link is emailed; the password works once the link is opened.</summary>
public sealed class RegisterEmailRequest
{
    [Required, StringLength(100)]
    public string FirstName { get; init; } = string.Empty;

    [StringLength(100)]
    public string? LastName { get; init; }

    [Required, EmailAddress, StringLength(256)]
    public string Email { get; init; } = string.Empty;

    /// <summary>At least 8 characters with a letter and a number.</summary>
    [Required, StringLength(128, MinimumLength = 8)]
    public string Password { get; init; } = string.Empty;
}

public sealed class EmailOnlyRequest
{
    [Required, EmailAddress, StringLength(256)]
    public string Email { get; init; } = string.Empty;
}

/// <summary>The token from an emailed link (?token=...).</summary>
public sealed class EmailTokenRequest
{
    [Required, StringLength(200)]
    public string Token { get; init; } = string.Empty;
}

public sealed class ResetPasswordRequest
{
    [Required, StringLength(200)]
    public string Token { get; init; } = string.Empty;

    [Required, StringLength(128, MinimumLength = 8)]
    public string NewPassword { get; init; } = string.Empty;
}

/// <summary>Set (no password yet) or change the password of the signed-in user.</summary>
public sealed class ChangePasswordRequest
{
    /// <summary>Required when the account already has a password.</summary>
    [StringLength(128)]
    public string? CurrentPassword { get; init; }

    [Required, StringLength(128, MinimumLength = 8)]
    public string NewPassword { get; init; } = string.Empty;
}

/// <summary>The ID token (JWT "credential") from Google Identity Services on the login page.</summary>
public sealed class GoogleLoginRequest
{
    [Required, StringLength(4096)]
    public string IdToken { get; init; } = string.Empty;
}

/// <summary>The user access token from the Facebook JavaScript SDK (FB.login) on the login page.</summary>
public sealed class FacebookLoginRequest
{
    [Required, StringLength(1024)]
    public string AccessToken { get; init; } = string.Empty;
}

/// <summary>A plain confirmation for the user (the same text whether or not the email is registered).</summary>
public sealed record MessageResponse(string Message);

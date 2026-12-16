namespace Viento.Models.Identity;

/// <summary>Why an OTP was sent. Values match identity.OtpRequests.Purpose.</summary>
public enum OtpPurpose : byte
{
    CustomerLogin = 1,
    SellerSignup = 2,
    SellerLogin = 3,
    ChangeMobile = 4,
    AdminLogin = 5,
}

/// <summary>Values match identity.Users.Status.</summary>
public enum UserStatus : byte
{
    Active = 1,
    Blocked = 2,
    Deleted = 3,
}

/// <summary>Values match identity.LoginAudit.Method.</summary>
public enum LoginMethod : byte
{
    Otp = 1,
    Password = 2,
    Refresh = 3,
    Google = 5,
    Facebook = 6,
}

/// <summary>Row from identity.usp_User_GetAuth (first result set). Internal: never returned to clients.</summary>
public sealed class UserAuthRecord
{
    public long Id { get; init; }
    public long? PersonId { get; init; }
    /// <summary>Null for accounts created by Google, Facebook or email sign-up.</summary>
    public string? MobileE164 { get; init; }
    public DateTime? MobileVerifiedAt { get; init; }
    public string? Email { get; init; }
    public DateTime? EmailVerifiedAt { get; init; }
    public string? PasswordHash { get; init; }
    public UserStatus Status { get; init; }
    public Guid SecurityStamp { get; init; }
    public byte FailedLoginCount { get; init; }
    public DateTime? LockoutEndAt { get; init; }
    public DateTime? LastLoginAt { get; init; }
    public DateTime CreatedAt { get; init; }
}

/// <summary>A user with their roles and permissions, as needed to issue a token.</summary>
public sealed record UserAuth(UserAuthRecord User, IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions);

public sealed class OtpCreateResult
{
    public Guid RequestId { get; init; }
    public DateTime ExpiresAt { get; init; }
    public int ResendAfterSeconds { get; init; }
}

/// <summary>Values of the Result column returned by identity.usp_Otp_Verify.</summary>
public enum OtpVerifyStatus : byte
{
    Ok = 0,
    WrongCode = 1,
    Expired = 2,
    TooManyAttempts = 3,
    NotFound = 4,
}

public sealed class OtpVerifyResult
{
    public OtpVerifyStatus Result { get; init; }
    public int AttemptsLeft { get; init; }
    public string? MobileE164 { get; init; }
    public long? UserId { get; init; }
}

public sealed class RegisterByMobileResult
{
    public long UserId { get; init; }
    public bool IsNew { get; init; }
}

/// <summary>Values of the Result column returned by identity.usp_RefreshToken_Rotate.</summary>
public enum RefreshRotateStatus : byte
{
    Ok = 0,
    NotFound = 1,
    Expired = 2,
    Reused = 3,
    Revoked = 4,
}

public sealed class RefreshRotateResult
{
    public RefreshRotateStatus Result { get; init; }
    public long? UserId { get; init; }
}

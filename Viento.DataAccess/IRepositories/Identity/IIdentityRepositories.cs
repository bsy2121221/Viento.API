using Viento.Models.Identity;

namespace Viento.DataAccess.IRepositories.Identity;

public interface IOtpRepository
{
    /// <summary>identity.usp_Otp_Create. Throws BusinessException (429) when a send limit is hit.</summary>
    Task<OtpCreateResult> CreateAsync(Guid requestId, string mobileE164, OtpPurpose purpose, long? userId,
        string otpHash, string? ipHash, OtpLimits limits, CancellationToken cancellationToken = default);

    /// <summary>identity.usp_Otp_Verify. Consumes the OTP on success.</summary>
    Task<OtpVerifyResult> VerifyAsync(Guid requestId, string? mobileE164, OtpPurpose purpose, string otpHash,
        CancellationToken cancellationToken = default);
}

public sealed record OtpLimits(int TtlSeconds, int MaxAttempts, int CooldownSeconds, int MaxPerMobilePerHour, int MaxPerIpPerHour);

public interface IUserRepository
{
    Task<UserAuth?> GetAuthByIdAsync(long userId, CancellationToken cancellationToken = default);
    Task<UserAuth?> GetAuthByMobileAsync(string mobileE164, CancellationToken cancellationToken = default);
    Task<UserAuth?> GetAuthByEmailAsync(string email, CancellationToken cancellationToken = default);

    Task<RegisterByMobileResult> RegisterByMobileAsync(string mobileE164, long? personId, string roleName,
        CancellationToken cancellationToken = default);

    Task SetPersonAsync(long userId, long personId, CancellationToken cancellationToken = default);

    Task RecordLoginAsync(long userId, LoginMethod method, string? identifier, string? ipHash, string? userAgent,
        CancellationToken cancellationToken = default);

    /// <summary>Returns the lockout end time if this failure locked the account.</summary>
    Task<DateTime?> RecordLoginFailureAsync(long? userId, string? identifier, LoginMethod method, string reason,
        string? ipHash, string? userAgent, CancellationToken cancellationToken = default);

    Task<long> CreateAdminAsync(string email, string mobileE164, string passwordHash, long? personId, string roleName,
        long? createdBy, CancellationToken cancellationToken = default);

    Task<bool> AnyAdminExistsAsync(CancellationToken cancellationToken = default);
}

public interface IRefreshTokenRepository
{
    Task CreateAsync(long userId, string tokenHash, DateTime expiresAt, string? deviceInfo, string? ipHash,
        CancellationToken cancellationToken = default);

    Task<RefreshRotateResult> RotateAsync(string tokenHash, string newTokenHash, DateTime newExpiresAt, string? deviceInfo,
        string? ipHash, CancellationToken cancellationToken = default);

    Task RevokeAsync(string tokenHash, bool allForUser, CancellationToken cancellationToken = default);
}

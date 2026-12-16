using Dapper;
using Viento.DataAccess.Execution;
using Viento.DataAccess.IRepositories.Identity;
using Viento.Models.Identity;

namespace Viento.DataAccess.Repositories.Identity;

internal sealed class OtpRepository(IStoredProcedureExecutor sp) : IOtpRepository
{
    public async Task<OtpCreateResult> CreateAsync(Guid requestId, string mobileE164, OtpPurpose purpose, long? userId,
        string otpHash, string? ipHash, OtpLimits limits, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<OtpCreateResult>("[identity].[usp_Otp_Create]", new
        {
            Id = requestId,
            MobileE164 = mobileE164,
            Purpose = (byte)purpose,
            UserId = userId,
            OtpHash = otpHash,
            IpHash = ipHash,
            limits.TtlSeconds,
            MaxAttempts = (byte)limits.MaxAttempts,
            limits.CooldownSeconds,
            limits.MaxPerMobilePerHour,
            limits.MaxPerIpPerHour,
        }, cancellationToken))!;

    public async Task<OtpVerifyResult> VerifyAsync(Guid requestId, string? mobileE164, OtpPurpose purpose, string otpHash,
        CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<OtpVerifyResult>("[identity].[usp_Otp_Verify]", new
        {
            RequestId = requestId,
            MobileE164 = mobileE164,
            Purpose = (byte)purpose,
            OtpHash = otpHash,
        }, cancellationToken))!;
}

internal sealed class UserRepository(IStoredProcedureExecutor sp) : IUserRepository
{
    private const string GetAuth = "[identity].[usp_User_GetAuth]";

    public Task<UserAuth?> GetAuthByIdAsync(long userId, CancellationToken cancellationToken = default) =>
        LoadAsync(new { UserId = userId }, cancellationToken);

    public Task<UserAuth?> GetAuthByMobileAsync(string mobileE164, CancellationToken cancellationToken = default) =>
        LoadAsync(new { MobileE164 = mobileE164 }, cancellationToken);

    public Task<UserAuth?> GetAuthByEmailAsync(string email, CancellationToken cancellationToken = default) =>
        LoadAsync(new { Email = email }, cancellationToken);

    private Task<UserAuth?> LoadAsync(object parameters, CancellationToken cancellationToken) =>
        sp.QueryMultipleAsync(GetAuth, parameters, async grid =>
        {
            var user = await grid.ReadSingleOrDefaultAsync<UserAuthRecord>();
            var roles = (await grid.ReadAsync<string>()).AsList();
            var permissions = (await grid.ReadAsync<string>()).AsList();
            return user is null ? null : new UserAuth(user, roles, permissions);
        }, cancellationToken);

    public async Task<RegisterByMobileResult> RegisterByMobileAsync(string mobileE164, long? personId, string roleName,
        CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<RegisterByMobileResult>("[identity].[usp_User_RegisterByMobile]",
            new { MobileE164 = mobileE164, PersonId = personId, RoleName = roleName }, cancellationToken))!;

    public Task SetPersonAsync(long userId, long personId, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[identity].[usp_User_SetPerson]", new { UserId = userId, PersonId = personId }, cancellationToken);

    public Task RecordLoginAsync(long userId, LoginMethod method, string? identifier, string? ipHash, string? userAgent,
        CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[identity].[usp_User_RecordLogin]", new
        {
            UserId = userId,
            Method = (byte)method,
            Identifier = identifier,
            IpHash = ipHash,
            UserAgent = userAgent,
        }, cancellationToken);

    public Task<DateTime?> RecordLoginFailureAsync(long? userId, string? identifier, LoginMethod method, string reason,
        string? ipHash, string? userAgent, CancellationToken cancellationToken = default) =>
        sp.ExecuteScalarAsync<DateTime?>("[identity].[usp_User_RecordLoginFailure]", new
        {
            UserId = userId,
            Identifier = identifier,
            Method = (byte)method,
            Reason = reason,
            IpHash = ipHash,
            UserAgent = userAgent,
        }, cancellationToken);

    public async Task<long> CreateAdminAsync(string email, string mobileE164, string passwordHash, long? personId, string roleName,
        long? createdBy, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<long>("[identity].[usp_User_CreateAdmin]", new
        {
            Email = email,
            MobileE164 = mobileE164,
            PasswordHash = passwordHash,
            PersonId = personId,
            RoleName = roleName,
            CreatedBy = createdBy,
        }, cancellationToken);

    public async Task<bool> AnyAdminExistsAsync(CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<bool>("[identity].[usp_User_ExistsAnyAdmin]", cancellationToken: cancellationToken);
}

internal sealed class RefreshTokenRepository(IStoredProcedureExecutor sp) : IRefreshTokenRepository
{
    public Task CreateAsync(long userId, string tokenHash, DateTime expiresAt, string? deviceInfo, string? ipHash,
        CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[identity].[usp_RefreshToken_Create]", new
        {
            UserId = userId,
            TokenHash = tokenHash,
            ExpiresAt = expiresAt,
            DeviceInfo = deviceInfo,
            IpHash = ipHash,
        }, cancellationToken);

    public async Task<RefreshRotateResult> RotateAsync(string tokenHash, string newTokenHash, DateTime newExpiresAt,
        string? deviceInfo, string? ipHash, CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<RefreshRotateResult>("[identity].[usp_RefreshToken_Rotate]", new
        {
            TokenHash = tokenHash,
            NewTokenHash = newTokenHash,
            NewExpiresAt = newExpiresAt,
            DeviceInfo = deviceInfo,
            IpHash = ipHash,
        }, cancellationToken))!;

    public Task RevokeAsync(string tokenHash, bool allForUser, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[identity].[usp_RefreshToken_Revoke]", new { TokenHash = tokenHash, AllForUser = allForUser }, cancellationToken);
}

internal sealed class UserAccountRepository(IStoredProcedureExecutor sp) : IUserAccountRepository
{
    public async Task<RegisterByMobileResult> CreateByEmailAsync(string email, string passwordHash, long personId, string roleName,
        CancellationToken cancellationToken = default) =>
        (await sp.QuerySingleOrDefaultAsync<RegisterByMobileResult>("[identity].[usp_User_CreateByEmail]",
            new { Email = email, PasswordHash = passwordHash, PersonId = personId, RoleName = roleName }, cancellationToken))!;

    public Task SetPasswordAsync(long userId, string passwordHash, bool verifyEmail, bool revokeSessions, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[identity].[usp_User_SetPassword]",
            new { UserId = userId, PasswordHash = passwordHash, VerifyEmail = verifyEmail, RevokeSessions = revokeSessions }, cancellationToken);

    public Task<IReadOnlyList<long>> ListAdminIdsAsync(CancellationToken cancellationToken = default) =>
        sp.QueryAsync<long>("[identity].[usp_User_ListAdmins]", cancellationToken: cancellationToken);
}

internal sealed class UserTokenRepository(IStoredProcedureExecutor sp) : IUserTokenRepository
{
    public async Task<bool> CreateAsync(long userId, UserTokenPurpose purpose, string tokenHash, string email, int ttlMinutes, int maxPerHour,
        string? ipHash, CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<bool>("[identity].[usp_UserToken_Create]", new
        {
            UserId = userId,
            Purpose = (byte)purpose,
            TokenHash = tokenHash,
            Email = email,
            TtlMinutes = ttlMinutes,
            MaxPerHour = maxPerHour,
            IpHash = ipHash,
        }, cancellationToken);

    public Task<long?> ConsumeAsync(string tokenHash, UserTokenPurpose purpose, CancellationToken cancellationToken = default) =>
        sp.ExecuteScalarAsync<long?>("[identity].[usp_UserToken_Consume]", new { TokenHash = tokenHash, Purpose = (byte)purpose }, cancellationToken);
}

internal sealed class ExternalLoginRepository(IStoredProcedureExecutor sp) : IExternalLoginRepository
{
    public Task<long?> FindUserAsync(ExternalProvider provider, string providerKey, CancellationToken cancellationToken = default) =>
        sp.ExecuteScalarAsync<long?>("[identity].[usp_ExternalLogin_Find]", new { Provider = (byte)provider, ProviderKey = providerKey }, cancellationToken);

    public Task LinkAsync(long userId, ExternalProvider provider, string providerKey, string email, CancellationToken cancellationToken = default) =>
        sp.ExecuteAsync("[identity].[usp_ExternalLogin_Link]",
            new { UserId = userId, Provider = (byte)provider, ProviderKey = providerKey, Email = email }, cancellationToken);

    public async Task<long> CreateUserAsync(string? email, long personId, string roleName, ExternalProvider provider, string providerKey,
        CancellationToken cancellationToken = default) =>
        await sp.ExecuteScalarAsync<long>("[identity].[usp_User_CreateExternal]", new
        {
            Email = email,
            PersonId = personId,
            RoleName = roleName,
            Provider = (byte)provider,
            ProviderKey = providerKey,
        }, cancellationToken);
}

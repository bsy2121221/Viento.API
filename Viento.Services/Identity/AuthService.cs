using Microsoft.Extensions.Logging;
using Viento.Auth.Authorization;
using Viento.Auth.Security;
using Viento.Auth.Tokens;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories.Identity;
using Viento.DataAccess.IRepositories.People;
using Viento.DataAccess.IRepositories.Sellers;
using Viento.Models.Common;
using Viento.Models.Identity;

namespace Viento.Services.Identity;

/// <summary>A successful sign-in: the JSON body for the client plus the refresh token for the httpOnly cookie.</summary>
public sealed record AuthSession(AuthResponse Response, RefreshToken RefreshToken);

public interface IAuthService
{
    /// <summary>Step 1 of customer sign-in / sign-up. The response is the same whether or not the number is registered.</summary>
    Task<Result<OtpChallengeResponse>> SendOtpAsync(SendOtpRequest request, ClientContext client, CancellationToken cancellationToken = default);

    /// <summary>Step 2: verifies the OTP, creates the account if the number is new, and signs the user in.</summary>
    Task<Result<AuthSession>> VerifyOtpAsync(VerifyOtpRequest request, ClientContext client, CancellationToken cancellationToken = default);

    /// <summary>Exchanges a refresh token (from the cookie) for a new access token and a rotated refresh token.</summary>
    Task<Result<AuthSession>> RefreshAsync(string? refreshToken, ClientContext client, CancellationToken cancellationToken = default);

    Task LogoutAsync(string? refreshToken, bool allDevices, CancellationToken cancellationToken = default);

    /// <summary>Admin step 1: email + password. On success an OTP is sent to the admin's registered mobile.</summary>
    Task<Result<OtpChallengeResponse>> AdminLoginAsync(AdminLoginRequest request, ClientContext client, CancellationToken cancellationToken = default);

    /// <summary>Admin step 2: OTP from the registered mobile.</summary>
    Task<Result<AuthSession>> AdminVerifyOtpAsync(AdminVerifyOtpRequest request, ClientContext client, CancellationToken cancellationToken = default);
}

internal sealed class AuthService(
    IOtpService otp,
    IUserRepository users,
    IPersonRepository persons,
    IRefreshTokenRepository refreshTokens,
    ISellerRepository sellers,
    IUnitOfWork unitOfWork,
    ITokenService tokens,
    IPasswordHasher passwords,
    IClock clock,
    ILogger<AuthService> logger) : IAuthService, ISessionStarter
{
    private static readonly OtpPurpose[] PublicPurposes = [OtpPurpose.CustomerLogin, OtpPurpose.SellerSignup, OtpPurpose.SellerLogin];

    private static bool IsSellerPurpose(OtpPurpose purpose) => purpose is OtpPurpose.SellerSignup or OtpPurpose.SellerLogin;

    private static readonly Error BadCredentials =
        Error.Unauthorized("Identity.InvalidCredentials", "Incorrect email or password.");

    private static readonly Error SessionExpired =
        Error.Unauthorized("Identity.SessionExpired", "Your session has expired. Please sign in again.");

    public async Task<Result<OtpChallengeResponse>> SendOtpAsync(SendOtpRequest request, ClientContext client,
        CancellationToken cancellationToken = default)
    {
        if (!PublicPurposes.Contains(request.Purpose))
            return Error.Validation("Identity.PurposeNotAvailable", "This sign-in type is not available yet.");

        var mobile = PhoneNumber.Create(request.Mobile);
        if (mobile.IsFailure) return mobile.Error;

        return await otp.SendAsync(mobile.Value, request.Purpose, null, client, cancellationToken);
    }

    public async Task<Result<AuthSession>> VerifyOtpAsync(VerifyOtpRequest request, ClientContext client,
        CancellationToken cancellationToken = default)
    {
        if (!PublicPurposes.Contains(request.Purpose))
            return Error.Validation("Identity.PurposeNotAvailable", "This sign-in type is not available yet.");

        var mobile = PhoneNumber.Create(request.Mobile);
        if (mobile.IsFailure) return mobile.Error;

        var verified = await otp.VerifyAsync(request.RequestId, mobile.Value, request.Purpose, request.Otp, cancellationToken);
        if (verified.IsFailure)
        {
            await users.RecordLoginFailureAsync(null, mobile.Value.E164, LoginMethod.Otp, verified.Error.Code,
                otp.HashIp(client.IpAddress), client.UserAgent, cancellationToken);
            return verified.Error;
        }

        var existing = await users.GetAuthByMobileAsync(mobile.Value.E164, cancellationToken);
        if (existing is not null)
        {
            var blocked = CheckCanSignIn(existing.User);
            if (blocked is not null) return blocked;
        }

        // One login, routed by the role the number is registered with:
        //  - Admin numbers never get a session from a mobile OTP alone (that would skip the password step).
        //    The client sends them to the admin login instead.
        //  - A seller signing in on the customer page is signed in as the seller; no Customer role is added.
        if (existing is not null && existing.Roles.Any(r => r is Roles.Admin or Roles.SuperAdmin))
        {
            logger.LogWarning("Mobile OTP sign-in refused for admin user {UserId}; admins must use the admin login.", existing.User.Id);
            return Error.Forbidden("Identity.UseAdminLogin",
                "This number belongs to an admin account. Please sign in from the admin login with your email and password.");
        }

        if (request.Purpose == OtpPurpose.CustomerLogin && existing is not null && existing.Roles.Contains(Roles.Seller))
            return await StartSessionAsync(existing.User.Id, false, LoginMethod.Otp, mobile.Value.E164, client, cancellationToken);

        var isSeller = IsSellerPurpose(request.Purpose);

        // Seller sign-in (not sign-up) is only for numbers that already have a seller account.
        if (request.Purpose == OtpPurpose.SellerLogin
            && (existing is null || await sellers.GetByOwnerAsync(existing.User.Id, cancellationToken) is null))
            return Error.NotFound("Sellers.NotRegistered", "No seller account is registered with this number. Choose Start selling to register.");

        // One transaction: an empty profile if the user has none, the user (Customer or Seller role) and, for sellers,
        // the Draft seller account. Signing in again simply adds the missing role / seller row.
        RegisterByMobileResult registered;
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var personId = existing?.User.PersonId ?? await persons.CreateAsync(null, null, null, null, cancellationToken);
            registered = await users.RegisterByMobileAsync(mobile.Value.E164, personId, isSeller ? Roles.Seller : Roles.Customer, cancellationToken);
            if (isSeller)
            {
                var seller = await sellers.CreateAsync(registered.UserId, personId, cancellationToken);
                if (seller.IsNew) logger.LogInformation("Seller account {SellerId} created for user {UserId}.", seller.SellerId, registered.UserId);
            }
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }

        if (registered.IsNew) logger.LogInformation("New {Kind} account {UserId} created by OTP.", isSeller ? "seller" : "customer", registered.UserId);

        return await StartSessionAsync(registered.UserId, registered.IsNew, LoginMethod.Otp, mobile.Value.E164, client, cancellationToken);
    }

    public async Task<Result<AuthSession>> RefreshAsync(string? refreshToken, ClientContext client, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return SessionExpired;

        var next = tokens.CreateRefreshToken();
        var rotated = await refreshTokens.RotateAsync(tokens.HashToken(refreshToken), next.TokenHash, next.ExpiresAtUtc,
            client.UserAgent, otp.HashIp(client.IpAddress), cancellationToken);

        if (rotated.Result == RefreshRotateStatus.Reused)
            logger.LogWarning("Refresh token re-use detected; all sessions of the user were revoked.");

        if (rotated.Result != RefreshRotateStatus.Ok || rotated.UserId is not { } userId)
            return SessionExpired;

        var auth = await users.GetAuthByIdAsync(userId, cancellationToken);
        if (auth is null || CheckCanSignIn(auth.User) is not null)
        {
            await refreshTokens.RevokeAsync(next.TokenHash, allForUser: true, cancellationToken);
            return SessionExpired;
        }

        return new AuthSession(await BuildResponseAsync(auth, isNew: false, cancellationToken), next);
    }

    public async Task LogoutAsync(string? refreshToken, bool allDevices, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return;
        await refreshTokens.RevokeAsync(tokens.HashToken(refreshToken), allDevices, cancellationToken);
    }

    public async Task<Result<OtpChallengeResponse>> AdminLoginAsync(AdminLoginRequest request, ClientContext client,
        CancellationToken cancellationToken = default)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var auth = await users.GetAuthByEmailAsync(email, cancellationToken);
        var ipHash = otp.HashIp(client.IpAddress);

        // Always run BCrypt, even for unknown emails, so response time does not reveal which emails exist.
        var passwordOk = passwords.Verify(request.Password, auth?.User.PasswordHash ?? string.Empty);
        var isAdmin = auth is not null && auth.Roles.Any(r => r is Roles.Admin or Roles.SuperAdmin);

        if (auth is not null && auth.User.LockoutEndAt > clock.UtcNow)
            return Locked(auth.User.LockoutEndAt.Value);

        if (auth is null || !isAdmin || !passwordOk)
        {
            var lockedUntil = await users.RecordLoginFailureAsync(isAdmin ? auth!.User.Id : null, email, LoginMethod.Password,
                "InvalidCredentials", ipHash, client.UserAgent, cancellationToken);
            return lockedUntil is { } until ? Locked(until) : BadCredentials;
        }

        var blocked = CheckCanSignIn(auth.User);
        if (blocked is not null) return blocked;

        var mobile = PhoneNumber.Create(auth.User.MobileE164);
        if (mobile.IsFailure)
            return Error.Failure("Identity.AdminMobileInvalid", "The admin account has no valid mobile number for the login OTP.");

        return await otp.SendAsync(mobile.Value, OtpPurpose.AdminLogin, auth.User.Id, client, cancellationToken);
    }

    public async Task<Result<AuthSession>> AdminVerifyOtpAsync(AdminVerifyOtpRequest request, ClientContext client,
        CancellationToken cancellationToken = default)
    {
        var verified = await otp.VerifyAsync(request.RequestId, null, OtpPurpose.AdminLogin, request.Otp, cancellationToken);
        if (verified.IsFailure) return verified.Error;

        if (verified.Value.UserId is not { } userId)
            return Error.Validation("Identity.OtpNotFound", "This OTP is no longer valid. Please sign in again.");

        return await StartSessionAsync(userId, false, LoginMethod.Password, null, client, cancellationToken, requireAdmin: true);
    }

    // ---------------------------------------------------------------------------------------------

    public async Task<Result<AuthSession>> StartSessionAsync(long userId, bool isNew, LoginMethod method, string? identifier,
        ClientContext client, CancellationToken cancellationToken, bool requireAdmin = false)
    {
        var auth = await users.GetAuthByIdAsync(userId, cancellationToken);
        if (auth is null) return Error.Unauthorized("Identity.UserNotFound", "Account not found.");

        var blocked = CheckCanSignIn(auth.User);
        if (blocked is not null) return blocked;

        if (requireAdmin && !auth.Roles.Any(r => r is Roles.Admin or Roles.SuperAdmin))
            return Error.Forbidden("Identity.NotAdmin", "This account cannot sign in to the admin panel.");

        var ipHash = otp.HashIp(client.IpAddress);
        var refresh = tokens.CreateRefreshToken();
        await refreshTokens.CreateAsync(userId, refresh.TokenHash, refresh.ExpiresAtUtc, client.UserAgent, ipHash, cancellationToken);
        await users.RecordLoginAsync(userId, method, identifier ?? auth.User.Email, ipHash, client.UserAgent, cancellationToken);

        return new AuthSession(await BuildResponseAsync(auth, isNew, cancellationToken), refresh);
    }

    private async Task<AuthResponse> BuildResponseAsync(UserAuth auth, bool isNew, CancellationToken cancellationToken)
    {
        var person = auth.User.PersonId is { } personId ? await persons.GetByIdAsync(personId, cancellationToken) : null;
        var seller = auth.Roles.Contains(Roles.Seller) ? await sellers.GetByOwnerAsync(auth.User.Id, cancellationToken) : null;
        var access = tokens.CreateAccessToken(new TokenSubject(auth.User.Id, auth.User.MobileE164, auth.Roles, auth.Permissions, seller?.Id));
        var mobile = PhoneNumber.TryParse(auth.User.MobileE164, out var phone) ? phone : null;

        return new AuthResponse
        {
            AccessToken = access.Token,
            ExpiresAtUtc = access.ExpiresAtUtc,
            User = new SessionUser
            {
                Id = auth.User.Id,
                Mobile = mobile?.National ?? auth.User.MobileE164 ?? string.Empty,
                FirstName = person?.FirstName,
                LastName = person?.LastName,
                DisplayName = person?.FullName ?? (mobile is not null ? OtpService.Mask(mobile) : auth.User.Email ?? auth.User.MobileE164 ?? "VIENTO customer"),
                Email = person?.Email ?? auth.User.Email,
                Roles = auth.Roles,
                Permissions = auth.Permissions,
                IsProfileComplete = !string.IsNullOrWhiteSpace(person?.FirstName),
                HasPassword = !string.IsNullOrEmpty(auth.User.PasswordHash),
                HasMobile = mobile is not null,
                IsNewUser = isNew,
                SellerCode = seller?.SellerCode,
                SellerStatus = seller?.Status,
            },
        };
    }

    public Error? CheckCanSignIn(UserAuthRecord user) => user.Status switch
    {
        UserStatus.Blocked => Error.Forbidden("Identity.AccountBlocked", "Your account has been blocked. Please contact support."),
        UserStatus.Deleted => Error.Forbidden("Identity.AccountDeleted", "This account has been deleted."),
        _ when user.LockoutEndAt > clock.UtcNow => Locked(user.LockoutEndAt.Value),
        _ => null,
    };

    private Error Locked(DateTime until)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling((until - clock.UtcNow).TotalMinutes));
        return Error.TooManyRequests("Identity.AccountLocked",
            $"Too many failed attempts. Try again in {minutes} minute{(minutes == 1 ? "" : "s")}.");
    }
}

/// <summary>Issues a session for a user whose identity is already proven (OTP, password, Google, Facebook, email link).</summary>
public interface ISessionStarter
{
    /// <summary>Checks the account can sign in, stores a refresh token, writes the login audit and builds the response.</summary>
    Task<Result<AuthSession>> StartSessionAsync(long userId, bool isNew, LoginMethod method, string? identifier,
        ClientContext client, CancellationToken cancellationToken, bool requireAdmin = false);

    /// <summary>Null when the user may sign in, otherwise the reason (blocked, deleted, locked).</summary>
    Error? CheckCanSignIn(UserAuthRecord user);
}

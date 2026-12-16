using System.Net;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.Auth.Authorization;
using Viento.Auth.Security;
using Viento.Auth.Tokens;
using Viento.DataAccess.Context;
using Viento.DataAccess.IRepositories.Identity;
using Viento.DataAccess.IRepositories.People;
using Viento.Models.Common;
using Viento.Models.Identity;
using Viento.Services.Content;
using Viento.Services.Infrastructure.Messaging;
using Viento.Services.Notifications;

namespace Viento.Services.Identity;

/// <summary>Admin settings (content.PlatformSettings, group "login") for the sign-in options on the login page.</summary>
public static class SignInSettings
{
    public const string PasswordEnabled = "auth.passwordEnabled";
    public const string GoogleEnabled = "auth.googleEnabled";
    public const string GoogleClientId = "auth.googleClientId";
    public const string FacebookEnabled = "auth.facebookEnabled";
    public const string FacebookAppId = "auth.facebookAppId";
}

/// <summary>
/// Sign-in without an OTP: password (email or mobile), email sign-up with a verification link, forgot / reset /
/// change password, and Google / Facebook. Each option can be switched off by the admin (see <see cref="SignInSettings"/>).
/// Admin accounts are never signed in here; they must use the admin login (password + OTP).
/// </summary>
public interface IAccountService
{
    Task<Result<AuthSession>> PasswordLoginAsync(PasswordLoginRequest request, ClientContext client, CancellationToken cancellationToken = default);

    Task<Result<MessageResponse>> RegisterAsync(RegisterEmailRequest request, ClientContext client, CancellationToken cancellationToken = default);

    Task<Result<AuthSession>> VerifyEmailAsync(EmailTokenRequest request, ClientContext client, CancellationToken cancellationToken = default);

    /// <summary>Always the same answer, so it cannot be used to find out which emails are registered.</summary>
    Task<MessageResponse> ResendVerificationAsync(EmailOnlyRequest request, ClientContext client, CancellationToken cancellationToken = default);

    /// <summary>Always the same answer, so it cannot be used to find out which emails are registered.</summary>
    Task<MessageResponse> ForgotPasswordAsync(EmailOnlyRequest request, ClientContext client, CancellationToken cancellationToken = default);

    Task<Result<MessageResponse>> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default);

    Task<Result<MessageResponse>> ChangePasswordAsync(long userId, ChangePasswordRequest request, CancellationToken cancellationToken = default);

    Task<Result<AuthSession>> GoogleAsync(GoogleLoginRequest request, ClientContext client, CancellationToken cancellationToken = default);

    Task<Result<AuthSession>> FacebookAsync(FacebookLoginRequest request, ClientContext client, CancellationToken cancellationToken = default);
}

internal sealed class AccountService(
    IUserRepository users,
    IUserAccountRepository accounts,
    IUserTokenRepository userTokens,
    IExternalLoginRepository externalLogins,
    IPersonRepository persons,
    IUnitOfWork unitOfWork,
    ISessionStarter sessions,
    IOtpService otp,
    ITokenService tokens,
    IPasswordHasher passwords,
    IPlatformSettings settings,
    IEmailSender email,
    IGoogleTokenValidator google,
    IFacebookTokenValidator facebook,
    IClock clock,
    IOptions<AccountOptions> options,
    IOptions<NotificationOptions> notificationOptions,
    ILogger<AccountService> logger) : IAccountService
{
    private readonly AccountOptions _options = options.Value;

    private static readonly Error BadCredentials =
        Error.Unauthorized("Identity.InvalidCredentials", "Incorrect email / mobile number or password.");

    private static readonly Error UseAdminLogin = Error.Forbidden("Identity.UseAdminLogin",
        "This is an admin account. Please sign in from the admin login with your email, password and OTP.");

    private static readonly Error InvalidLink = Error.Validation("Identity.InvalidLink",
        "This link is invalid or has expired. Please request a new one.");

    private static readonly Error PasswordLoginOff = Error.Forbidden("Identity.PasswordLoginDisabled",
        "Password sign-in is switched off. Please sign in with your mobile number and OTP.");

    private const string ForgotMessage =
        "If an account is registered with this email, we have sent a link to reset the password. It is valid for {0} minutes. Check your spam folder too.";

    // ------------------------------------------------------------------ Password sign-in

    public async Task<Result<AuthSession>> PasswordLoginAsync(PasswordLoginRequest request, ClientContext client,
        CancellationToken cancellationToken = default)
    {
        if (!await IsOnAsync(SignInSettings.PasswordEnabled, true, cancellationToken)) return PasswordLoginOff;

        var identifier = request.Identifier.Trim();
        var byEmail = identifier.Contains('@');
        UserAuth? auth;
        if (byEmail)
        {
            identifier = identifier.ToLowerInvariant();
            auth = await users.GetAuthByEmailAsync(identifier, cancellationToken);
        }
        else
        {
            var mobile = PhoneNumber.Create(identifier);
            if (mobile.IsFailure) return Error.Validation("Identity.InvalidIdentifier", "Enter your email address or 10-digit mobile number.");
            identifier = mobile.Value.E164;
            auth = await users.GetAuthByMobileAsync(identifier, cancellationToken);
        }

        // Always run BCrypt, even for unknown accounts, so the response time does not reveal which accounts exist.
        var passwordOk = passwords.Verify(request.Password, auth?.User.PasswordHash ?? string.Empty);

        if (auth is not null && auth.User.LockoutEndAt > clock.UtcNow) return sessions.CheckCanSignIn(auth.User)!;

        if (auth is null || !passwordOk)
        {
            var lockedUntil = await users.RecordLoginFailureAsync(auth?.User.Id, identifier, LoginMethod.Password, "InvalidCredentials",
                otp.HashIp(client.IpAddress), client.UserAgent, cancellationToken);
            if (lockedUntil is { } until && until > clock.UtcNow)
            {
                var minutes = Math.Max(1, (int)Math.Ceiling((until - clock.UtcNow).TotalMinutes));
                return Error.TooManyRequests("Identity.AccountLocked", $"Too many failed attempts. Try again in {minutes} minute{(minutes == 1 ? "" : "s")}.");
            }
            return BadCredentials;
        }

        if (IsAdmin(auth)) return UseAdminLogin;

        if (byEmail && auth.User.EmailVerifiedAt is null)
        {
            await SendVerificationAsync(auth.User.Id, auth.User.Email!, client, cancellationToken);
            return Error.Forbidden("Identity.EmailNotVerified",
                "Please verify your email first. We have sent a new verification link to your inbox.");
        }

        return await sessions.StartSessionAsync(auth.User.Id, false, LoginMethod.Password, identifier, client, cancellationToken);
    }

    // ------------------------------------------------------------------ Email sign-up and verification

    public async Task<Result<MessageResponse>> RegisterAsync(RegisterEmailRequest request, ClientContext client,
        CancellationToken cancellationToken = default)
    {
        if (!await IsOnAsync(SignInSettings.PasswordEnabled, true, cancellationToken)) return PasswordLoginOff;

        var address = request.Email.Trim().ToLowerInvariant();
        var weak = CustomerPasswordProblem(request.Password);
        if (weak is not null) return Error.Validation("Identity.WeakPassword", weak);
        var firstName = request.FirstName.Trim();
        if (firstName.Length == 0) return Error.Validation("Identity.FirstNameRequired", "Enter your first name.");

        // A pending sign-up (never verified or used) may be repeated; anything else with this email is a real account.
        var existing = await users.GetAuthByEmailAsync(address, cancellationToken);
        if (existing is not null && (existing.User.EmailVerifiedAt is not null || existing.User.MobileE164 is not null || existing.User.LastLoginAt is not null))
            return Error.Conflict("Identity.EmailTaken", "An account with this email already exists. Sign in, or use Forgot password.");

        RegisterByMobileResult created;
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var personId = existing?.User.PersonId
                ?? await persons.CreateAsync(firstName, NullIfEmpty(request.LastName), address, null, cancellationToken);
            created = await accounts.CreateByEmailAsync(address, passwords.Hash(request.Password), personId, Roles.Customer, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }

        if (created.IsNew) logger.LogInformation("New customer account {UserId} created by email sign-up (pending verification).", created.UserId);
        await SendVerificationAsync(created.UserId, address, client, cancellationToken);

        return new MessageResponse($"We have sent a verification link to {address}. Open it to finish creating your account (check your spam folder too).");
    }

    public async Task<Result<AuthSession>> VerifyEmailAsync(EmailTokenRequest request, ClientContext client, CancellationToken cancellationToken = default)
    {
        var userId = await userTokens.ConsumeAsync(tokens.HashToken(request.Token.Trim()), UserTokenPurpose.EmailVerification, cancellationToken);
        if (userId is not { } id) return InvalidLink;

        var auth = await users.GetAuthByIdAsync(id, cancellationToken);
        if (auth is null) return InvalidLink;
        if (IsAdmin(auth)) return UseAdminLogin;

        logger.LogInformation("Email verified for user {UserId}.", id);
        return await sessions.StartSessionAsync(id, auth.User.LastLoginAt is null, LoginMethod.Password, auth.User.Email, client, cancellationToken);
    }

    public async Task<MessageResponse> ResendVerificationAsync(EmailOnlyRequest request, ClientContext client, CancellationToken cancellationToken = default)
    {
        var address = request.Email.Trim().ToLowerInvariant();
        var auth = await users.GetAuthByEmailAsync(address, cancellationToken);
        if (auth is not null && auth.User.EmailVerifiedAt is null && auth.User.Status == UserStatus.Active && !IsAdmin(auth))
            await SendVerificationAsync(auth.User.Id, address, client, cancellationToken);

        return new MessageResponse("If this email has an account waiting for verification, we have sent a new link. Check your spam folder too.");
    }

    // ------------------------------------------------------------------ Forgot / reset / change password

    public async Task<MessageResponse> ForgotPasswordAsync(EmailOnlyRequest request, ClientContext client, CancellationToken cancellationToken = default)
    {
        var address = request.Email.Trim().ToLowerInvariant();
        var auth = await users.GetAuthByEmailAsync(address, cancellationToken);
        if (auth is not null && auth.User.Status == UserStatus.Active)
        {
            var token = NewToken();
            var created = await userTokens.CreateAsync(auth.User.Id, UserTokenPurpose.PasswordReset, tokens.HashToken(token), address,
                _options.PasswordResetMinutes, _options.MaxEmailsPerHour, otp.HashIp(client.IpAddress), cancellationToken);
            if (created)
            {
                var link = SiteLink($"/reset-password?token={token}");
                await TrySendAsync(address, "Reset your VIENTO password",
                    $"""
                     <p>Hello,</p>
                     <p>We received a request to reset the password of your VIENTO account. Click the button below to choose a new password.
                     The link works once and expires in {_options.PasswordResetMinutes} minutes.</p>
                     {Button(link, "Reset password")}
                     <p style="font-size:13px;color:#64748b">If the button does not work, copy this link into your browser:<br>{WebUtility.HtmlEncode(link)}</p>
                     <p>If you did not ask for this, you can ignore this email; your password stays the same.</p>
                     <p>Team VIENTO</p>
                     """,
                    $"Reset your VIENTO password (valid for {_options.PasswordResetMinutes} minutes):\n{link}\n\nIf you did not ask for this, ignore this email.\n\nTeam VIENTO",
                    cancellationToken);
                logger.LogInformation("Password reset link sent for user {UserId}.", auth.User.Id);
            }
            else
            {
                logger.LogWarning("Password reset for user {UserId} skipped: hourly limit reached.", auth.User.Id);
            }
        }

        return new MessageResponse(string.Format(ForgotMessage, _options.PasswordResetMinutes));
    }

    public async Task<Result<MessageResponse>> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default)
    {
        // Check the strength before using up the link, so a weak first try does not waste it.
        var weak = CustomerPasswordProblem(request.NewPassword);
        if (weak is not null) return Error.Validation("Identity.WeakPassword", weak);

        var tokenHash = tokens.HashToken(request.Token.Trim());
        var userId = await userTokens.ConsumeAsync(tokenHash, UserTokenPurpose.PasswordReset, cancellationToken);
        if (userId is not { } id) return InvalidLink;

        var auth = await users.GetAuthByIdAsync(id, cancellationToken);
        if (auth is null) return InvalidLink;
        if (IsAdmin(auth) && passwords.CheckStrength(request.NewPassword) is { } adminWeak)
            return Error.Validation("Identity.WeakPassword", $"Admin passwords need more: {adminWeak} Request a new link and try again.");

        await accounts.SetPasswordAsync(id, passwords.Hash(request.NewPassword), verifyEmail: true, revokeSessions: true, cancellationToken);
        logger.LogInformation("Password reset completed for user {UserId}; all sessions signed out.", id);

        return new MessageResponse("Your password has been changed. Please sign in with your new password.");
    }

    public async Task<Result<MessageResponse>> ChangePasswordAsync(long userId, ChangePasswordRequest request, CancellationToken cancellationToken = default)
    {
        var auth = await users.GetAuthByIdAsync(userId, cancellationToken);
        if (auth is null) return Error.NotFound("Identity.UserNotFound", "Account not found.");

        var hasPassword = !string.IsNullOrEmpty(auth.User.PasswordHash);
        if (hasPassword && !passwords.Verify(request.CurrentPassword ?? string.Empty, auth.User.PasswordHash!))
            return Error.Validation("Identity.WrongPassword", "Your current password is not correct.");

        var weak = IsAdmin(auth) ? passwords.CheckStrength(request.NewPassword) : CustomerPasswordProblem(request.NewPassword);
        if (weak is not null) return Error.Validation("Identity.WeakPassword", weak);

        await accounts.SetPasswordAsync(userId, passwords.Hash(request.NewPassword), verifyEmail: false, revokeSessions: false, cancellationToken);
        logger.LogInformation("Password {Action} by user {UserId}.", hasPassword ? "changed" : "set", userId);

        return new MessageResponse(hasPassword ? "Your password has been changed." : "Your password is set. You can now sign in with it.");
    }

    // ------------------------------------------------------------------ Google and Facebook

    public async Task<Result<AuthSession>> GoogleAsync(GoogleLoginRequest request, ClientContext client, CancellationToken cancellationToken = default)
    {
        var clientId = (await settings.GetAsync(SignInSettings.GoogleClientId, cancellationToken))?.Trim();
        if (!await IsOnAsync(SignInSettings.GoogleEnabled, false, cancellationToken) || string.IsNullOrWhiteSpace(clientId))
            return Error.Forbidden("Identity.GoogleDisabled", "Sign in with Google is not available right now.");

        var identity = await google.ValidateAsync(request.IdToken, clientId, cancellationToken);
        if (identity is null) return Error.Unauthorized("Identity.GoogleFailed", "Google sign-in failed. Please try again.");

        return await SignInExternalAsync(identity, LoginMethod.Google, client, cancellationToken);
    }

    public async Task<Result<AuthSession>> FacebookAsync(FacebookLoginRequest request, ClientContext client, CancellationToken cancellationToken = default)
    {
        var appId = (await settings.GetAsync(SignInSettings.FacebookAppId, cancellationToken))?.Trim();
        if (!await IsOnAsync(SignInSettings.FacebookEnabled, false, cancellationToken) || string.IsNullOrWhiteSpace(appId) || !facebook.IsConfigured)
            return Error.Forbidden("Identity.FacebookDisabled", "Sign in with Facebook is not available right now.");

        var identity = await facebook.ValidateAsync(request.AccessToken, appId, cancellationToken);
        if (identity is null) return Error.Unauthorized("Identity.FacebookFailed", "Facebook sign-in failed. Please try again.");

        return await SignInExternalAsync(identity, LoginMethod.Facebook, client, cancellationToken);
    }

    /// <summary>
    /// 1) Already linked → that user. 2) The provider's verified email matches an account → link it.
    /// 3) Otherwise a new customer account (no mobile) is created with the name from the provider.
    /// </summary>
    private async Task<Result<AuthSession>> SignInExternalAsync(ExternalIdentity identity, LoginMethod method, ClientContext client,
        CancellationToken cancellationToken)
    {
        var isNew = false;
        var userId = await externalLogins.FindUserAsync(identity.Provider, identity.Key, cancellationToken);

        if (userId is { } linkedId)
        {
            var linked = await users.GetAuthByIdAsync(linkedId, cancellationToken);
            if (linked is not null && IsAdmin(linked)) return UseAdminLogin;
        }
        else if (identity.Email is not null && await users.GetAuthByEmailAsync(identity.Email, cancellationToken) is { } byEmail)
        {
            if (IsAdmin(byEmail)) return UseAdminLogin;
            var blocked = sessions.CheckCanSignIn(byEmail.User);
            if (blocked is not null) return blocked;

            await externalLogins.LinkAsync(byEmail.User.Id, identity.Provider, identity.Key, identity.Email, cancellationToken);
            logger.LogInformation("{Provider} login linked to existing user {UserId} by verified email.", identity.Provider, byEmail.User.Id);
            userId = byEmail.User.Id;
        }
        else
        {
            await unitOfWork.BeginAsync(cancellationToken);
            try
            {
                var personId = await persons.CreateAsync(NullIfEmpty(identity.FirstName), NullIfEmpty(identity.LastName), identity.Email, null,
                    cancellationToken);
                userId = await externalLogins.CreateUserAsync(identity.Email, personId, Roles.Customer, identity.Provider, identity.Key,
                    cancellationToken);
                await unitOfWork.CommitAsync(cancellationToken);
            }
            catch
            {
                await unitOfWork.RollbackAsync(cancellationToken);
                throw;
            }
            isNew = true;
            logger.LogInformation("New customer account {UserId} created by {Provider} sign-in.", userId, identity.Provider);
        }

        return await sessions.StartSessionAsync(userId!.Value, isNew, method, identity.Email ?? $"{identity.Provider}:{identity.Key}", client,
            cancellationToken);
    }

    // ------------------------------------------------------------------ Helpers

    private async Task SendVerificationAsync(long userId, string address, ClientContext client, CancellationToken cancellationToken)
    {
        var token = NewToken();
        var created = await userTokens.CreateAsync(userId, UserTokenPurpose.EmailVerification, tokens.HashToken(token), address,
            _options.EmailVerificationHours * 60, _options.MaxEmailsPerHour, otp.HashIp(client.IpAddress), cancellationToken);
        if (!created)
        {
            logger.LogWarning("Verification email for user {UserId} skipped: hourly limit reached.", userId);
            return;
        }

        var link = SiteLink($"/verify-email?token={token}");
        await TrySendAsync(address, "Confirm your email for VIENTO",
            $"""
             <p>Welcome to VIENTO!</p>
             <p>Please confirm your email address to finish creating your account. The link expires in {_options.EmailVerificationHours} hours.</p>
             {Button(link, "Confirm my email")}
             <p style="font-size:13px;color:#64748b">If the button does not work, copy this link into your browser:<br>{WebUtility.HtmlEncode(link)}</p>
             <p>If you did not create a VIENTO account, you can ignore this email.</p>
             <p>Team VIENTO</p>
             """,
            $"Confirm your email for VIENTO (valid for {_options.EmailVerificationHours} hours):\n{link}\n\nIf you did not sign up, ignore this email.\n\nTeam VIENTO",
            cancellationToken);
    }

    /// <summary>A failed email is logged, not shown: the answers above must not depend on whether an account exists.</summary>
    private async Task TrySendAsync(string to, string subject, string html, string text, CancellationToken cancellationToken)
    {
        try
        {
            await email.SendAsync(new EmailMessage(to, subject, html, text), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Could not send the \"{Subject}\" email.", subject);
        }
    }

    private static string Button(string link, string label) =>
        $"""<p><a href="{WebUtility.HtmlEncode(link)}" style="display:inline-block;padding:12px 22px;background:#0b1f45;color:#ffffff;border-radius:999px;text-decoration:none;font-weight:700">{label}</a></p>""";

    private string SiteLink(string path) => notificationOptions.Value.PublicBaseUrl.TrimEnd('/') + path;

    /// <summary>32 random bytes, URL-safe. Only its SHA-256 hash is stored.</summary>
    private static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private async Task<bool> IsOnAsync(string key, bool defaultValue, CancellationToken cancellationToken)
    {
        var value = await settings.GetAsync(key, cancellationToken);
        return value is null ? defaultValue : string.Equals(value.Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAdmin(UserAuth auth) => auth.Roles.Any(r => r is Roles.Admin or Roles.SuperAdmin);

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Customers: at least 8 characters with a letter and a number (admins keep the stricter admin rule).</summary>
    internal static string? CustomerPasswordProblem(string password)
    {
        if (password.Length < 8) return "Use at least 8 characters.";
        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit)) return "Use at least one letter and one number.";
        return null;
    }
}

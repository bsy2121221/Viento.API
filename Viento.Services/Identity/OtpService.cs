using System.Security.Cryptography;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viento.Auth.Security;
using Viento.DataAccess.IRepositories.Identity;
using Viento.Models.Common;
using Viento.Models.Identity;
using Viento.Services.Infrastructure.Messaging;

namespace Viento.Services.Identity;

/// <summary>Bound from the "Otp" section.</summary>
public sealed class OtpOptions
{
    public const string SectionName = "Otp";

    public int TtlSeconds { get; set; } = 300;
    public int MaxAttempts { get; set; } = 5;
    public int CooldownSeconds { get; set; } = 30;
    public int MaxPerMobilePerHour { get; set; } = 5;
    public int MaxPerIpPerHour { get; set; } = 20;

    /// <summary>DLT template id registered for the OTP SMS (required by Indian SMS gateways in production).</summary>
    public string? DltTemplateId { get; set; }

    /// <summary>Development only: return the OTP in the API response so the UI can be tested without SMS. Ignored outside Development.</summary>
    public bool ExposeOtpInResponse { get; set; }
}

/// <summary>Who is calling, for rate limits and the audit log. The IP is only ever stored as a keyed hash.</summary>
public sealed record ClientContext(string? IpAddress, string? UserAgent);

/// <summary>Sends and verifies one-time passwords. The OTP itself is never stored or logged (except by the dev SMS sender).</summary>
public interface IOtpService
{
    Task<OtpChallengeResponse> SendAsync(PhoneNumber mobile, OtpPurpose purpose, long? userId, ClientContext client,
        CancellationToken cancellationToken = default);

    /// <summary>On success returns the verified mobile (E.164) and, for admin OTPs, the user id.</summary>
    Task<Result<(string MobileE164, long? UserId)>> VerifyAsync(Guid requestId, PhoneNumber? mobile, OtpPurpose purpose, string otp,
        CancellationToken cancellationToken = default);

    string? HashIp(string? ipAddress);
}

internal sealed class OtpService(
    IOtpRepository repository,
    ISmsSender sms,
    ISecureHasher hasher,
    IOptions<OtpOptions> options,
    IHostEnvironment environment,
    ILogger<OtpService> logger) : IOtpService
{
    private readonly OtpOptions _options = options.Value;

    public async Task<OtpChallengeResponse> SendAsync(PhoneNumber mobile, OtpPurpose purpose, long? userId, ClientContext client,
        CancellationToken cancellationToken = default)
    {
        var requestId = Guid.NewGuid();
        var otp = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

        var created = await repository.CreateAsync(
            requestId,
            mobile.E164,
            purpose,
            userId,
            HashOtp(requestId, otp),
            HashIp(client.IpAddress),
            new OtpLimits(_options.TtlSeconds, _options.MaxAttempts, _options.CooldownSeconds, _options.MaxPerMobilePerHour, _options.MaxPerIpPerHour),
            cancellationToken);

        var minutes = Math.Max(1, _options.TtlSeconds / 60);
        await sms.SendAsync(new SmsMessage(
            mobile.E164,
            $"{otp} is your VIENTO verification code. It is valid for {minutes} minutes. Do not share it with anyone.",
            _options.DltTemplateId), cancellationToken);

        logger.LogInformation("OTP sent for {Purpose} to {Mobile} (request {RequestId}).", purpose, Mask(mobile), requestId);

        return new OtpChallengeResponse
        {
            RequestId = created.RequestId,
            ExpiresAtUtc = DateTime.SpecifyKind(created.ExpiresAt, DateTimeKind.Utc),
            ResendAfterSeconds = created.ResendAfterSeconds,
            MaskedMobile = Mask(mobile),
            DevOtp = environment.IsDevelopment() && _options.ExposeOtpInResponse ? otp : null,
        };
    }

    public async Task<Result<(string MobileE164, long? UserId)>> VerifyAsync(Guid requestId, PhoneNumber? mobile, OtpPurpose purpose,
        string otp, CancellationToken cancellationToken = default)
    {
        // The request id is unique per OTP row (and that row belongs to one mobile), so hashing the OTP with
        // its request id means an OTP from one request can never be replayed on another.
        var result = await repository.VerifyAsync(requestId, mobile?.E164, purpose, HashOtp(requestId, otp), cancellationToken);

        return result.Result switch
        {
            OtpVerifyStatus.Ok => (result.MobileE164!, result.UserId),
            OtpVerifyStatus.WrongCode => Error.Validation("Identity.OtpInvalid",
                $"Incorrect OTP. {result.AttemptsLeft} attempt{(result.AttemptsLeft == 1 ? "" : "s")} left."),
            OtpVerifyStatus.Expired => Expired(),
            OtpVerifyStatus.TooManyAttempts => TooMany(),
            _ => NotFound(),
        };
    }

    public string? HashIp(string? ipAddress) =>
        string.IsNullOrWhiteSpace(ipAddress) ? null : hasher.Hash("ip", ipAddress);

    private string HashOtp(Guid requestId, string otp) =>
        hasher.Hash("otp", $"{requestId:N}:{otp}");

    private static Error Expired() =>
        Error.Validation("Identity.OtpExpired", "This OTP has expired. Please request a new one.");

    private static Error TooMany() =>
        Error.TooManyRequests("Identity.OtpAttemptsExceeded", "Too many incorrect attempts. Please request a new OTP.");

    private static Error NotFound() =>
        Error.Validation("Identity.OtpNotFound", "This OTP is no longer valid. Please request a new one.");

    /// <summary>"+91 98XXXXXX10"</summary>
    public static string Mask(PhoneNumber mobile)
    {
        var n = mobile.National;
        return $"+91 {n[..2]}XXXXXX{n[^2..]}";
    }
}

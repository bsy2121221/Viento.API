namespace Viento.API.Common;

/// <summary>URL versioning: every controller route starts with api/v{n}. A breaking change gets a new version prefix.</summary>
public static class ApiRoutes
{
    public const string V1 = "api/v1";
}

/// <summary>Rate limiting policy names used with [EnableRateLimiting(...)].</summary>
public static class RateLimitPolicies
{
    /// <summary>OTP send/verify: strict, per IP.</summary>
    public const string Otp = "otp";

    /// <summary>Login and token refresh: moderate, per IP.</summary>
    public const string Auth = "auth";

    /// <summary>Checkout session creation and payment: per IP.</summary>
    public const string Checkout = "checkout";
}

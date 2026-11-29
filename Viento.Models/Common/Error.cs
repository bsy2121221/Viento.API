namespace Viento.Models.Common;

/// <summary>Kind of failure. Decides the HTTP status code returned to the client.</summary>
public enum ErrorType
{
    Failure = 0,         // 500
    Validation = 1,      // 400
    Unauthorized = 2,    // 401
    Forbidden = 3,       // 403
    NotFound = 4,        // 404
    Conflict = 5,        // 409
    TooManyRequests = 6, // 429
}

/// <summary>A business error with a stable code the frontend can switch on, e.g. "Identity.OtpExpired".</summary>
public sealed record Error(string Code, string Message, ErrorType Type = ErrorType.Failure)
{
    public static readonly Error None = new(string.Empty, string.Empty);

    public static Error Failure(string code, string message) => new(code, message, ErrorType.Failure);
    public static Error Validation(string code, string message) => new(code, message, ErrorType.Validation);
    public static Error Unauthorized(string code, string message) => new(code, message, ErrorType.Unauthorized);
    public static Error Forbidden(string code, string message) => new(code, message, ErrorType.Forbidden);
    public static Error NotFound(string code, string message) => new(code, message, ErrorType.NotFound);
    public static Error Conflict(string code, string message) => new(code, message, ErrorType.Conflict);
    public static Error TooManyRequests(string code, string message) => new(code, message, ErrorType.TooManyRequests);
}

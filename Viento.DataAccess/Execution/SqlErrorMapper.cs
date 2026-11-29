using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.SqlClient;
using Viento.Models.Common;

namespace Viento.DataAccess.Execution;

/// <summary>
/// Turns SQL errors raised by stored procedures into typed <see cref="Error"/>s.
///
/// Convention for business errors in procedures:
///   THROW 5MSSS, N'Code|Message', 1;
///   - 5M   = module prefix (see <see cref="Modules"/>), e.g. 51 = Identity
///   - SSS  = HTTP-like status: 400, 401, 403, 404, 409, 429. Anything else is treated as 400.
///   - Message may start with "Code|" to give the frontend a stable code, e.g.
///     THROW 51404, N'Identity.UserNotFound|User not found.', 1;
/// </summary>
public static class SqlErrorMapper
{
    public const int UserErrorBase = 50000;

    /// <summary>Error number prefix (first two digits) → module name. Keep in sync with Viento.Data/README.md.</summary>
    public static readonly IReadOnlyDictionary<int, string> Modules = new Dictionary<int, string>
    {
        [50] = "Common",
        [51] = "Identity",
        [52] = "People",
        [53] = "Catalog",
        [54] = "Sellers",
        [55] = "Inventory",
        [56] = "Cart",
        [57] = "Ordering",
        [58] = "Payments",
        [59] = "Shipping",
        [60] = "Promotions",
        [61] = "Reviews",
        [62] = "Finance",
        [63] = "Notifications",
        [64] = "Content",
        [65] = "Support",
        [66] = "Reporting",
    };

    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;
    private const int ForeignKeyViolation = 547;

    public static bool TryMap(SqlException exception, [NotNullWhen(true)] out Error? error)
    {
        error = exception.Number switch
        {
            >= UserErrorBase and < 100000 => MapBusinessError(exception.Number, exception.Message),
            UniqueIndexViolation or UniqueConstraintViolation =>
                Error.Conflict("Common.Duplicate", "A record with the same details already exists."),
            ForeignKeyViolation =>
                Error.Validation("Common.InvalidReference", "The record refers to data that does not exist or is still in use."),
            _ => null,
        };
        return error is not null;
    }

    private static Error MapBusinessError(int number, string rawMessage)
    {
        var module = Modules.TryGetValue(number / 1000, out var name) ? name : "Common";
        var type = (number % 1000) switch
        {
            401 => ErrorType.Unauthorized,
            403 => ErrorType.Forbidden,
            404 => ErrorType.NotFound,
            409 => ErrorType.Conflict,
            429 => ErrorType.TooManyRequests,
            _ => ErrorType.Validation,
        };

        var separator = rawMessage.IndexOf('|');
        var (code, message) = separator > 0
            ? (rawMessage[..separator].Trim(), rawMessage[(separator + 1)..].Trim())
            : ($"{module}.E{number}", rawMessage.Trim());

        return new Error(code, message, type);
    }
}

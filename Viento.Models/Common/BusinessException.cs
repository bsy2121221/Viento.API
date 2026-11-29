namespace Viento.Models.Common;

/// <summary>
/// Thrown when a stored procedure raises a business error (THROW 50000+). The global exception
/// handler turns it into a ProblemDetails response with the right status code.
/// </summary>
public sealed class BusinessException(Error error, Exception? innerException = null)
    : Exception(error.Message, innerException)
{
    public Error Error { get; } = error;
}

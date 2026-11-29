namespace Viento.Services.People;

/// <summary>ROWVERSION values travel to the client as base64 strings and come back unchanged on update.</summary>
internal static class RowVersion
{
    public static string Encode(byte[] value) => value.Length == 0 ? string.Empty : Convert.ToBase64String(value);

    /// <summary>Null when the client sent nothing or something that is not a valid row version (then no concurrency check is made).</summary>
    public static byte[]? Decode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        Span<byte> buffer = stackalloc byte[8];
        return Convert.TryFromBase64String(value, buffer, out var written) && written == 8 ? buffer.ToArray() : null;
    }
}

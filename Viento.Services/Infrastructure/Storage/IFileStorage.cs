namespace Viento.Services.Infrastructure.Storage;

public enum FileVisibility
{
    /// <summary>Product images, banners, logos. Served directly by URL.</summary>
    Public,

    /// <summary>KYC documents, invoices. Never served directly; read through an authorised endpoint.</summary>
    Private,
}

/// <param name="Key">Storage key, e.g. "products/2026/11/abc123.webp". Save this in the database.</param>
/// <param name="PublicUrl">URL for public files, null for private files.</param>
public sealed record StoredFile(string Key, string? PublicUrl, long SizeBytes, string ContentType);

/// <summary>File storage. Development writes to local disk; production will use Azure Blob or S3.</summary>
public interface IFileStorage
{
    /// <param name="folder">Logical folder such as "products" or "kyc". Letters, digits, '-' and '/' only.</param>
    Task<StoredFile> SaveAsync(Stream content, string fileName, string contentType, string folder,
        FileVisibility visibility, CancellationToken cancellationToken = default);

    /// <summary>Opens a stored file, or null if it does not exist.</summary>
    Task<Stream?> OpenReadAsync(string key, FileVisibility visibility, CancellationToken cancellationToken = default);

    Task DeleteAsync(string key, FileVisibility visibility, CancellationToken cancellationToken = default);
}

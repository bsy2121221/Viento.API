using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Viento.Services.Infrastructure.Storage;

/// <summary>Bound from the "Storage" section.</summary>
public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>Folder for public files, relative to the API content root. Served at <see cref="PublicRequestPath"/>.</summary>
    public string PublicRoot { get; set; } = "storage/public";

    /// <summary>Folder for private files (KYC etc.), relative to the content root. Never served as static files.</summary>
    public string PrivateRoot { get; set; } = "storage/private";

    public string PublicRequestPath { get; set; } = "/files";

    /// <summary>Base URL of the API used to build absolute public URLs, e.g. "https://localhost:7139".</summary>
    public string PublicBaseUrl { get; set; } = string.Empty;
}

/// <summary>Development storage on the local disk. File names are always generated; the client's name is used only for its extension.</summary>
internal sealed partial class LocalFileStorage(IOptions<StorageOptions> options, IHostEnvironment environment) : IFileStorage
{
    private readonly StorageOptions _options = options.Value;

    public async Task<StoredFile> SaveAsync(Stream content, string fileName, string contentType, string folder,
        FileVisibility visibility, CancellationToken cancellationToken = default)
    {
        if (!SafeFolder().IsMatch(folder)) throw new ArgumentException("Invalid storage folder.", nameof(folder));

        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (extension.Length > 10 || !SafeExtension().IsMatch(extension)) extension = string.Empty;

        var now = DateTime.UtcNow;
        var key = $"{folder.Trim('/')}/{now:yyyy}/{now:MM}/{Guid.NewGuid():N}{extension}";
        var path = ResolvePath(key, visibility);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        await using (var file = File.Create(path))
            await content.CopyToAsync(file, cancellationToken);

        var size = new FileInfo(path).Length;
        var url = visibility == FileVisibility.Public
            ? $"{_options.PublicBaseUrl.TrimEnd('/')}{_options.PublicRequestPath}/{key}"
            : null;

        return new StoredFile(key, url, size, contentType);
    }

    public Task<Stream?> OpenReadAsync(string key, FileVisibility visibility, CancellationToken cancellationToken = default)
    {
        var path = ResolvePath(key, visibility);
        Stream? stream = File.Exists(path) ? File.OpenRead(path) : null;
        return Task.FromResult(stream);
    }

    public Task DeleteAsync(string key, FileVisibility visibility, CancellationToken cancellationToken = default)
    {
        var path = ResolvePath(key, visibility);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    public string RootFor(FileVisibility visibility) => Path.GetFullPath(Path.Combine(
        environment.ContentRootPath,
        visibility == FileVisibility.Public ? _options.PublicRoot : _options.PrivateRoot));

    /// <summary>Maps a key to a full path and blocks "../" escapes out of the root folder.</summary>
    private string ResolvePath(string key, FileVisibility visibility)
    {
        var root = RootFor(visibility);
        var full = Path.GetFullPath(Path.Combine(root, key));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Invalid storage key.", nameof(key));
        return full;
    }

    [GeneratedRegex(@"^[a-z0-9\-/]{1,100}$")]
    private static partial Regex SafeFolder();

    [GeneratedRegex(@"^\.[a-z0-9]+$")]
    private static partial Regex SafeExtension();
}

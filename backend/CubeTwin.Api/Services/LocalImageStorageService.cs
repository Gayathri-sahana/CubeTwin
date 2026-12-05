using Microsoft.Extensions.Options;

namespace CubeTwin.Api.Services;

/// <summary>
/// Stores uploaded parcel images on local disk using sanitized GUID filenames,
/// keeping large binary payloads out of PostgreSQL.
/// </summary>
public class LocalImageStorageService : IImageStorageService
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp"
    };

    private readonly string _baseDirectory;

    public LocalImageStorageService(IOptions<ConveyorVisionOptions> options, IWebHostEnvironment env)
    {
        var configured = options.Value.StoragePath;
        _baseDirectory = Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(env.ContentRootPath, configured);

        Directory.CreateDirectory(_baseDirectory);
    }

    public async Task<string> SaveImageAsync(
        Stream content,
        string originalFileName,
        CancellationToken cancellationToken = default)
    {
        var ext = Path.GetExtension(originalFileName);
        if (string.IsNullOrWhiteSpace(ext) || !AllowedExtensions.Contains(ext))
        {
            throw new InvalidOperationException(
                "Unsupported image format. Allowed formats: .jpg, .jpeg, .png, .webp.");
        }

        var safeFileName = $"{Guid.NewGuid():N}{ext.ToLowerInvariant()}";
        var fullPath = ResolveSafePath(safeFileName);

        await using var fileStream = new FileStream(
            fullPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 81920,
            useAsync: true);

        await content.CopyToAsync(fileStream, cancellationToken);
        return safeFileName;
    }

    public Task<Stream?> OpenReadAsync(string imageReference, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imageReference))
            return Task.FromResult<Stream?>(null);

        var fullPath = ResolveSafePath(imageReference);
        if (!File.Exists(fullPath))
            return Task.FromResult<Stream?>(null);

        Stream stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Task.FromResult<Stream?>(stream);
    }

    public bool Exists(string imageReference)
    {
        if (string.IsNullOrWhiteSpace(imageReference)) return false;
        var fullPath = ResolveSafePath(imageReference);
        return File.Exists(fullPath);
    }

    public Task DeleteAsync(string imageReference, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imageReference)) return Task.CompletedTask;

        var fullPath = ResolveSafePath(imageReference);
        if (File.Exists(fullPath))
            File.Delete(fullPath);

        return Task.CompletedTask;
    }

    public string GetContentType(string imageReference)
    {
        return Path.GetExtension(imageReference).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => "image/jpeg"
        };
    }

    private string ResolveSafePath(string fileName)
    {
        var cleanName = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(cleanName) || cleanName != fileName)
            throw new InvalidOperationException("Invalid image reference.");

        var fullPath = Path.GetFullPath(Path.Combine(_baseDirectory, cleanName));
        var normalizedBase = Path.GetFullPath(_baseDirectory);
        if (!fullPath.StartsWith(normalizedBase, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Invalid image storage path.");

        return fullPath;
    }
}

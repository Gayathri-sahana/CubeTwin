using Microsoft.Extensions.Options;

namespace CubeTwin.Api.Services;

/// <summary>
/// Stores uploaded parcel images on local disk using sanitized GUID filenames,
/// keeping large binary payloads out of PostgreSQL.
/// </summary>
public class LocalImageStorageService : IImageStorageService
{
    private readonly string _baseDirectory;
    private readonly ILogger<LocalImageStorageService>? _logger;

    public LocalImageStorageService(
        IOptions<ConveyorVisionOptions> options,
        IWebHostEnvironment env,
        ILogger<LocalImageStorageService>? logger = null)
    {
        _logger = logger;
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
        var safeFileName = ParcelImageStorageHelper.CreateUniqueImageReference(originalFileName);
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
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(imageReference))
            return Task.FromResult<Stream?>(null);

        var fullPath = ResolveSafePath(imageReference);
        if (!File.Exists(fullPath))
            return Task.FromResult<Stream?>(null);

        Stream stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return Task.FromResult<Stream?>(stream);
    }

    public bool Exists(string imageReference)
    {
        if (string.IsNullOrWhiteSpace(imageReference)) return false;
        var fullPath = ResolveSafePath(imageReference);
        return File.Exists(fullPath);
    }

    public Task<bool> ExistsAsync(string imageReference, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Exists(imageReference));
    }

    public Task DeleteAsync(string imageReference, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(imageReference)) return Task.CompletedTask;

        try
        {
            var fullPath = ResolveSafePath(imageReference);
            if (File.Exists(fullPath))
                File.Delete(fullPath);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to delete local parcel image {ImageReference}", imageReference);
        }

        return Task.CompletedTask;
    }

    public Task<ParcelImageMetadata> GetMetadataAsync(string imageReference, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(imageReference))
        {
            return Task.FromResult(new ParcelImageMetadata(string.Empty, "application/octet-stream", null, false));
        }

        var fullPath = ResolveSafePath(imageReference);
        if (!File.Exists(fullPath))
        {
            return Task.FromResult(new ParcelImageMetadata(imageReference, GetContentType(imageReference), null, false));
        }

        var info = new FileInfo(fullPath);
        return Task.FromResult(new ParcelImageMetadata(
            imageReference,
            GetContentType(imageReference),
            info.Length,
            true));
    }

    public string GetContentType(string imageReference) =>
        ParcelImageStorageHelper.ResolveContentType(imageReference);

    private string ResolveSafePath(string fileName)
    {
        var cleanName = ParcelImageStorageHelper.SanitizeImageReference(fileName);
        var fullPath = Path.GetFullPath(Path.Combine(_baseDirectory, cleanName));
        var normalizedBase = Path.GetFullPath(_baseDirectory);
        if (!fullPath.StartsWith(normalizedBase, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Invalid image storage path.");

        return fullPath;
    }
}

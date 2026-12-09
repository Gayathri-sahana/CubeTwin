namespace CubeTwin.Api.Services;

public sealed record ParcelImageMetadata(
    string ImageReference,
    string ContentType,
    long? SizeBytes,
    bool Exists);

public interface IParcelImageStorage
{
    Task<string> SaveImageAsync(Stream content, string originalFileName, CancellationToken cancellationToken = default);
    Task<Stream?> OpenReadAsync(string imageReference, CancellationToken cancellationToken = default);
    bool Exists(string imageReference);
    Task<bool> ExistsAsync(string imageReference, CancellationToken cancellationToken = default);
    Task DeleteAsync(string imageReference, CancellationToken cancellationToken = default);
    Task<ParcelImageMetadata> GetMetadataAsync(string imageReference, CancellationToken cancellationToken = default);
    string GetContentType(string imageReference);
}

public interface IImageStorageService : IParcelImageStorage
{
    Task<bool> IParcelImageStorage.ExistsAsync(string imageReference, CancellationToken cancellationToken) =>
        Task.FromResult(Exists(imageReference));

    Task<ParcelImageMetadata> IParcelImageStorage.GetMetadataAsync(string imageReference, CancellationToken cancellationToken) =>
        Task.FromResult(new ParcelImageMetadata(
            imageReference,
            GetContentType(imageReference),
            null,
            Exists(imageReference)));
}

public static class ParcelImageStorageHelper
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp"
    };

    public static string ValidateAndNormalizeExtension(string originalFileName)
    {
        var ext = Path.GetExtension(originalFileName);
        if (string.IsNullOrWhiteSpace(ext) || !AllowedExtensions.Contains(ext))
        {
            throw new InvalidOperationException(
                "Unsupported image format. Allowed formats: .jpg, .jpeg, .png, .webp.");
        }
        return ext.ToLowerInvariant();
    }

    public static string CreateUniqueImageReference(string originalFileName)
    {
        var ext = ValidateAndNormalizeExtension(originalFileName);
        return $"{Guid.NewGuid():N}{ext}";
    }

    public static string SanitizeImageReference(string imageReference)
    {
        if (string.IsNullOrWhiteSpace(imageReference))
            throw new InvalidOperationException("Invalid image reference.");

        var cleanName = Path.GetFileName(imageReference);
        if (string.IsNullOrWhiteSpace(cleanName) ||
            cleanName != imageReference ||
            cleanName.Contains("..", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Invalid image reference.");
        }

        return cleanName;
    }

    public static string ResolveContentType(string imageReference)
    {
        return Path.GetExtension(imageReference).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => "image/jpeg"
        };
    }
}

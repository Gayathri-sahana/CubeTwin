using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Options;

namespace CubeTwin.Api.Services;

/// <summary>
/// Production Azure Blob Storage provider for Conveyor Vision parcel images.
/// Uses a private container (PublicAccessType.None), streams uploads/downloads directly,
/// and authenticates via Managed Identity (DefaultAzureCredential) or optional local dev connection string.
/// </summary>
public class AzureBlobParcelImageStorage : IImageStorageService
{
    private readonly BlobContainerClient _container;
    private readonly ILogger<AzureBlobParcelImageStorage> _logger;
    private readonly SemaphoreSlim _containerInitLock = new(1, 1);
    private volatile bool _containerEnsured;

    public AzureBlobParcelImageStorage(
        IOptions<ConveyorVisionOptions> options,
        ILogger<AzureBlobParcelImageStorage> logger)
        : this(BuildContainerClient(options.Value), logger)
    {
    }

    public AzureBlobParcelImageStorage(
        BlobContainerClient container,
        ILogger<AzureBlobParcelImageStorage> logger)
    {
        _container = container;
        _logger = logger;
    }

    public static BlobContainerClient BuildContainerClient(ConveyorVisionOptions opts)
    {
        var containerName = string.IsNullOrWhiteSpace(opts.AzureBlobContainerName)
            ? "parcel-images"
            : opts.AzureBlobContainerName.Trim().ToLowerInvariant();

        if (!string.IsNullOrWhiteSpace(opts.AzureBlobConnectionString))
        {
            return new BlobServiceClient(opts.AzureBlobConnectionString.Trim())
                .GetBlobContainerClient(containerName);
        }

        if (string.IsNullOrWhiteSpace(opts.AzureBlobServiceUri))
        {
            throw new InvalidOperationException(
                "AzureBlob storage requires either 'ConveyorVision:AzureBlobServiceUri' (Managed Identity) or 'ConveyorVision:AzureBlobConnectionString' (local dev/Azurite).");
        }

        var serviceUri = new Uri(opts.AzureBlobServiceUri.Trim().TrimEnd('/'));
        var credentialOptions = new DefaultAzureCredentialOptions();
        if (!string.IsNullOrWhiteSpace(opts.AzureManagedIdentityClientId))
        {
            credentialOptions.ManagedIdentityClientId = opts.AzureManagedIdentityClientId.Trim();
        }

        return new BlobServiceClient(serviceUri, new DefaultAzureCredential(credentialOptions))
            .GetBlobContainerClient(containerName);
    }

    private async Task EnsurePrivateContainerAsync(CancellationToken ct)
    {
        if (_containerEnsured) return;
        await _containerInitLock.WaitAsync(ct);
        try
        {
            if (_containerEnsured) return;
            await _container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: ct);
            _containerEnsured = true;
        }
        finally
        {
            _containerInitLock.Release();
        }
    }

    public async Task<string> SaveImageAsync(
        Stream content,
        string originalFileName,
        CancellationToken cancellationToken = default)
    {
        var blobName = ParcelImageStorageHelper.CreateUniqueImageReference(originalFileName);
        return await UploadNamedBlobAsync(blobName, content, cancellationToken);
    }

    /// <summary>
    /// Uploads a stream under an explicit sanitized blob name (used by image migration to preserve ImageReference).
    /// </summary>
    public async Task<string> UploadNamedBlobAsync(
        string imageReference,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        var safeName = ParcelImageStorageHelper.SanitizeImageReference(imageReference);
        await EnsurePrivateContainerAsync(cancellationToken);

        var blob = _container.GetBlobClient(safeName);
        var uploadOptions = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders
            {
                ContentType = ParcelImageStorageHelper.ResolveContentType(safeName)
            }
        };

        await blob.UploadAsync(content, uploadOptions, cancellationToken);
        return safeName;
    }

    public async Task<Stream?> OpenReadAsync(string imageReference, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imageReference))
            return null;

        var safeName = ParcelImageStorageHelper.SanitizeImageReference(imageReference);
        var blob = _container.GetBlobClient(safeName);

        try
        {
            return await blob.OpenReadAsync(cancellationToken: cancellationToken);
        }
        catch (RequestFailedException ex) when (ex.Status == 404 || ex.ErrorCode == "BlobNotFound")
        {
            return null;
        }
    }

    public bool Exists(string imageReference) =>
        ExistsAsync(imageReference, CancellationToken.None).GetAwaiter().GetResult();

    public async Task<bool> ExistsAsync(string imageReference, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imageReference))
            return false;

        var safeName = ParcelImageStorageHelper.SanitizeImageReference(imageReference);
        var blob = _container.GetBlobClient(safeName);
        var response = await blob.ExistsAsync(cancellationToken);
        return response.Value;
    }

    public async Task DeleteAsync(string imageReference, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imageReference))
            return;

        try
        {
            var safeName = ParcelImageStorageHelper.SanitizeImageReference(imageReference);
            var blob = _container.GetBlobClient(safeName);
            await blob.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete Azure blob parcel image {ImageReference}", imageReference);
        }
    }

    public async Task<ParcelImageMetadata> GetMetadataAsync(string imageReference, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imageReference))
            return new ParcelImageMetadata(string.Empty, "application/octet-stream", null, false);

        var safeName = ParcelImageStorageHelper.SanitizeImageReference(imageReference);
        var blob = _container.GetBlobClient(safeName);

        try
        {
            var props = await blob.GetPropertiesAsync(cancellationToken: cancellationToken);
            var contentType = string.IsNullOrWhiteSpace(props.Value.ContentType)
                ? ParcelImageStorageHelper.ResolveContentType(safeName)
                : props.Value.ContentType;
            return new ParcelImageMetadata(safeName, contentType, props.Value.ContentLength, true);
        }
        catch (RequestFailedException ex) when (ex.Status == 404 || ex.ErrorCode == "BlobNotFound")
        {
            return new ParcelImageMetadata(safeName, ParcelImageStorageHelper.ResolveContentType(safeName), null, false);
        }
    }

    public string GetContentType(string imageReference) =>
        ParcelImageStorageHelper.ResolveContentType(imageReference);
}

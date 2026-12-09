using System.Collections.Concurrent;
using Xunit;
using Azure;
using Azure.Core;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using CubeTwin.Api.Controllers;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CubeTwin.Api.Tests;

public class ParcelImageStorageTests : IDisposable
{
    private readonly string _tempRoot;

    public ParcelImageStorageTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"cubetwin-storage-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private LocalImageStorageService CreateLocalService()
    {
        var opts = Options.Create(new ConveyorVisionOptions
        {
            StorageProvider = "Local",
            StoragePath = _tempRoot
        });
        return new LocalImageStorageService(opts, new TestWebHostEnvironment(_tempRoot), NullLogger<LocalImageStorageService>.Instance);
    }

    [Fact]
    public async Task LocalStorage_SaveOpenMetadataExistsDelete_WorksEndToEnd()
    {
        var service = CreateLocalService();
        var payload = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3, 4 };
        await using var input = new MemoryStream(payload);

        var imageRef = await service.SaveImageAsync(input, "parcel-box.png");

        Assert.EndsWith(".png", imageRef, StringComparison.OrdinalIgnoreCase);
        Assert.True(service.Exists(imageRef));
        Assert.True(await service.ExistsAsync(imageRef));
        Assert.Equal("image/png", service.GetContentType(imageRef));

        var meta = await service.GetMetadataAsync(imageRef);
        Assert.True(meta.Exists);
        Assert.Equal("image/png", meta.ContentType);
        Assert.Equal(payload.Length, meta.SizeBytes);

        await using var opened = await service.OpenReadAsync(imageRef);
        Assert.NotNull(opened);
        using var copy = new MemoryStream();
        await opened!.CopyToAsync(copy);
        Assert.Equal(payload, copy.ToArray());

        await service.DeleteAsync(imageRef);
        Assert.False(service.Exists(imageRef));
        Assert.Null(await service.OpenReadAsync(imageRef));
    }

    [Theory]
    [InlineData("parcel.exe")]
    [InlineData("parcel.txt")]
    [InlineData("noextension")]
    public async Task LocalStorage_InvalidExtension_ThrowsInvalidOperationException(string fileName)
    {
        var service = CreateLocalService();
        await using var input = new MemoryStream([1, 2, 3]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveImageAsync(input, fileName));
    }

    [Theory]
    [InlineData("../secret.png")]
    [InlineData("sub/parcel.jpg")]
    [InlineData("..\\parcel.webp")]
    public async Task LocalStorage_PathTraversalReference_ThrowsInvalidOperationException(string badRef)
    {
        var service = CreateLocalService();

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.OpenReadAsync(badRef));
    }

    [Fact]
    public async Task LocalStorage_MissingFile_ReturnsNullAndNotExists()
    {
        var service = CreateLocalService();
        var missing = "does-not-exist.jpg";

        Assert.False(await service.ExistsAsync(missing));
        Assert.Null(await service.OpenReadAsync(missing));
        var meta = await service.GetMetadataAsync(missing);
        Assert.False(meta.Exists);
    }

    [Fact]
    public async Task LocalStorage_CancelledToken_ThrowsOperationCanceledException()
    {
        var service = CreateLocalService();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await using var input = new MemoryStream([1, 2, 3]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SaveImageAsync(input, "box.jpg", cts.Token));
    }

    [Fact]
    public async Task AzureBlobStorage_CreatesPrivateContainerAndPreservesContentType()
    {
        var container = new InMemoryBlobContainerClient();
        var storage = new AzureBlobParcelImageStorage(container, NullLogger<AzureBlobParcelImageStorage>.Instance);
        var payload = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 42, 99 };

        await using var input = new MemoryStream(payload);
        var blobName = await storage.SaveImageAsync(input, "label.jpeg");

        Assert.Equal(PublicAccessType.None, container.LastCreatedPublicAccessType);
        Assert.EndsWith(".jpeg", blobName);
        Assert.True(await storage.ExistsAsync(blobName));

        var meta = await storage.GetMetadataAsync(blobName);
        Assert.True(meta.Exists);
        Assert.Equal("image/jpeg", meta.ContentType);
        Assert.Equal(payload.Length, meta.SizeBytes);

        await using var downloaded = await storage.OpenReadAsync(blobName);
        Assert.NotNull(downloaded);
        using var ms = new MemoryStream();
        await downloaded!.CopyToAsync(ms);
        Assert.Equal(payload, ms.ToArray());
    }

    [Fact]
    public async Task AzureBlobStorage_MissingBlob_ReturnsNullAndNotExists()
    {
        var container = new InMemoryBlobContainerClient();
        var storage = new AzureBlobParcelImageStorage(container, NullLogger<AzureBlobParcelImageStorage>.Instance);

        Assert.False(await storage.ExistsAsync("missing.png"));
        Assert.Null(await storage.OpenReadAsync("missing.png"));
        var meta = await storage.GetMetadataAsync("missing.png");
        Assert.False(meta.Exists);
    }

    [Fact]
    public async Task AzureBlobStorage_FailedUpload_PropagatesException()
    {
        var container = new InMemoryBlobContainerClient { FailUploads = true };
        var storage = new AzureBlobParcelImageStorage(container, NullLogger<AzureBlobParcelImageStorage>.Instance);
        await using var input = new MemoryStream([1, 2, 3]);

        await Assert.ThrowsAsync<RequestFailedException>(() => storage.SaveImageAsync(input, "fail.png"));
    }

    [Fact]
    public async Task AzureBlobStorage_FailedDelete_LogsAndDoesNotThrow()
    {
        var container = new InMemoryBlobContainerClient { FailDeletes = true };
        var storage = new AzureBlobParcelImageStorage(container, NullLogger<AzureBlobParcelImageStorage>.Instance);

        await storage.DeleteAsync("any.png");
    }

    [Fact]
    public void AzureBlobStorage_BuildContainerClient_WithoutUriOrConnectionString_Throws()
    {
        var opts = new ConveyorVisionOptions
        {
            StorageProvider = "AzureBlob",
            AzureBlobContainerName = "parcel-images"
        };

        Assert.Throws<InvalidOperationException>(() => AzureBlobParcelImageStorage.BuildContainerClient(opts));
    }

    [Fact]
    public async Task ParcelImageMigrator_DryRunAndUploadAndSkipAndVerifiedDelete_WorksSafely()
    {
        var file1 = Path.Combine(_tempRoot, "aaa111.png");
        var file2 = Path.Combine(_tempRoot, "bbb222.jpg");
        await File.WriteAllBytesAsync(file1, [1, 2, 3, 4, 5]);
        await File.WriteAllBytesAsync(file2, [10, 20, 30]);

        var container = new InMemoryBlobContainerClient();
        // Pre-seed bbb222.jpg so it must be skipped without overwriting.
        container.SeedBlob("bbb222.jpg", [99, 99], "image/jpeg");

        var azureStorage = new AzureBlobParcelImageStorage(container, NullLogger<AzureBlobParcelImageStorage>.Instance);
        var opts = Options.Create(new ConveyorVisionOptions { StoragePath = _tempRoot });
        var migrator = new ParcelImageMigrator(opts, new TestWebHostEnvironment(_tempRoot), azureStorage, NullLogger<ParcelImageMigrator>.Instance);

        // 1. Dry run: no uploads, no deletions
        var dryReport = await migrator.MigrateAsync(dryRun: true, deleteVerifiedSource: true);
        Assert.Equal(2, dryReport.TotalLocalFiles);
        Assert.Equal(1, dryReport.UploadedAndVerified);
        Assert.Equal(1, dryReport.SkippedAlreadyExists);
        Assert.Equal(0, dryReport.DeletedSourceFiles);
        Assert.False(await azureStorage.ExistsAsync("aaa111.png"));
        Assert.True(File.Exists(file1));

        // 2. Real upload without deleting local source
        var uploadReport = await migrator.MigrateAsync(dryRun: false, deleteVerifiedSource: false);
        Assert.Equal(1, uploadReport.UploadedAndVerified);
        Assert.Equal(1, uploadReport.SkippedAlreadyExists);
        Assert.Equal(0, uploadReport.DeletedSourceFiles);
        Assert.Empty(uploadReport.Errors);
        Assert.True(await azureStorage.ExistsAsync("aaa111.png"));
        Assert.True(File.Exists(file1));
        // Pre-seeded blob was not overwritten
        var existingMeta = await azureStorage.GetMetadataAsync("bbb222.jpg");
        Assert.Equal(2, existingMeta.SizeBytes);

        // 3. Upload + delete verified source on a new file
        var file3 = Path.Combine(_tempRoot, "ccc333.webp");
        await File.WriteAllBytesAsync(file3, [7, 8, 9, 10]);
        var deleteReport = await migrator.MigrateAsync(dryRun: false, deleteVerifiedSource: true);
        Assert.Equal(1, deleteReport.UploadedAndVerified);
        Assert.Equal(2, deleteReport.SkippedAlreadyExists);
        Assert.Equal(1, deleteReport.DeletedSourceFiles);
        Assert.False(File.Exists(file3));
        Assert.True(await azureStorage.ExistsAsync("ccc333.webp"));
    }

    [Fact]
    public void ConveyorVisionController_ImageEndpoint_RequiresOperationsStaffOrAdmin()
    {
        var controllerType = typeof(ConveyorVisionController);
        var classAuthorize = controllerType.GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .FirstOrDefault();

        Assert.NotNull(classAuthorize);
        Assert.Equal(AuthPolicies.OperationsStaffOrAdmin, classAuthorize!.Policy);

        var getImageMethod = controllerType.GetMethod(nameof(ConveyorVisionController.GetImage));
        Assert.NotNull(getImageMethod);
        Assert.Empty(getImageMethod!.GetCustomAttributes(typeof(AllowAnonymousAttribute), inherit: true));
    }

    private sealed class TestWebHostEnvironment(string contentRootPath) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "CubeTwin.Api.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = contentRootPath;
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class InMemoryBlobContainerClient : BlobContainerClient
    {
        private readonly ConcurrentDictionary<string, (byte[] Data, string ContentType)> _blobs = new(StringComparer.OrdinalIgnoreCase);

        public PublicAccessType? LastCreatedPublicAccessType { get; private set; }
        public bool FailUploads { get; set; }
        public bool FailDeletes { get; set; }

        public void SeedBlob(string name, byte[] data, string contentType) =>
            _blobs[name] = (data, contentType);

        public override Task<Response<BlobContainerInfo>> CreateIfNotExistsAsync(
            PublicAccessType publicAccessType = PublicAccessType.None,
            IDictionary<string, string>? metadata = null,
            BlobContainerEncryptionScopeOptions? encryptionScopeOptions = null,
            CancellationToken cancellationToken = default)
        {
            LastCreatedPublicAccessType = publicAccessType;
            var info = BlobsModelFactory.BlobContainerInfo(ETag.All, DateTimeOffset.UtcNow);
            return Task.FromResult(Response.FromValue(info, new FakeResponse(201)));
        }

        public override BlobClient GetBlobClient(string blobName) =>
            new InMemoryBlobClient(this, blobName, _blobs);
    }

    private sealed class InMemoryBlobClient(
        InMemoryBlobContainerClient container,
        string blobName,
        ConcurrentDictionary<string, (byte[] Data, string ContentType)> store) : BlobClient
    {
        public override async Task<Response<BlobContentInfo>> UploadAsync(
            Stream content,
            BlobUploadOptions options,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (container.FailUploads)
            {
                throw new RequestFailedException(500, "Simulated upload failure");
            }

            using var ms = new MemoryStream();
            await content.CopyToAsync(ms, cancellationToken);
            store[blobName] = (ms.ToArray(), options.HttpHeaders?.ContentType ?? "application/octet-stream");
            var info = BlobsModelFactory.BlobContentInfo(ETag.All, DateTimeOffset.UtcNow, null, null, null, 1);
            return Response.FromValue(info, new FakeResponse(201));
        }

        public override Task<Response<bool>> ExistsAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Response.FromValue(store.ContainsKey(blobName), new FakeResponse(200)));
        }

        public override Task<Stream> OpenReadAsync(
            long position = 0,
            int? bufferSize = null,
            BlobRequestConditions? conditions = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!store.TryGetValue(blobName, out var entry))
            {
                throw new RequestFailedException(404, "BlobNotFound", BlobErrorCode.BlobNotFound.ToString(), null);
            }

            Stream stream = new MemoryStream(entry.Data, writable: false);
            return Task.FromResult(stream);
        }

        public override Task<Stream> OpenReadAsync(
            BlobOpenReadOptions? options = null,
            CancellationToken cancellationToken = default) =>
            OpenReadAsync(0, null, null, cancellationToken);

        public override Task<Response<BlobProperties>> GetPropertiesAsync(
            BlobRequestConditions? conditions = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!store.TryGetValue(blobName, out var entry))
            {
                throw new RequestFailedException(404, "BlobNotFound", BlobErrorCode.BlobNotFound.ToString(), null);
            }

            var props = BlobsModelFactory.BlobProperties(
                contentLength: entry.Data.Length,
                contentType: entry.ContentType);
            return Task.FromResult(Response.FromValue(props, new FakeResponse(200)));
        }

        public override Task<Response<bool>> DeleteIfExistsAsync(
            DeleteSnapshotsOption snapshotsOption = DeleteSnapshotsOption.None,
            BlobRequestConditions? conditions = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (container.FailDeletes)
            {
                throw new RequestFailedException(500, "Simulated delete failure");
            }

            return Task.FromResult(Response.FromValue(store.TryRemove(blobName, out _), new FakeResponse(202)));
        }
    }

    private sealed class FakeResponse(int status) : Response
    {
        public override int Status => status;
        public override string ReasonPhrase => status.ToString();
        public override Stream? ContentStream { get; set; }
        public override string ClientRequestId { get; set; } = string.Empty;
        public override void Dispose() { }
        protected override bool ContainsHeader(string name) => false;
        protected override IEnumerable<HttpHeader> EnumerateHeaders() => [];
        protected override bool TryGetHeader(string name, out string value) { value = string.Empty; return false; }
        protected override bool TryGetHeaderValues(string name, out IEnumerable<string> values) { values = []; return false; }
    }
}

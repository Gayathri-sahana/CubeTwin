using Microsoft.Extensions.Options;

namespace CubeTwin.Api.Services;

public sealed record ImageMigrationReport(
    bool DryRun,
    int TotalLocalFiles,
    int UploadedAndVerified,
    int SkippedAlreadyExists,
    int DeletedSourceFiles,
    int FailedCount,
    IReadOnlyList<string> Errors);

/// <summary>
/// Safe, repeatable CLI utility to migrate existing local parcel images from
/// App_Data/conveyor-vision-images into private Azure Blob Storage while preserving
/// exact ImageReference filenames on Parcel records.
/// Usage: dotnet run -- --migrate-images [--dry-run] [--delete-verified-source]
/// </summary>
public sealed class ParcelImageMigrator
{
    public const string CommandLineFlag = "--migrate-images";

    private readonly string _localDirectory;
    private readonly AzureBlobParcelImageStorage _azureStorage;
    private readonly ILogger<ParcelImageMigrator> _logger;

    public ParcelImageMigrator(
        IOptions<ConveyorVisionOptions> options,
        IWebHostEnvironment env,
        AzureBlobParcelImageStorage azureStorage,
        ILogger<ParcelImageMigrator> logger)
    {
        var configured = options.Value.StoragePath;
        _localDirectory = Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(env.ContentRootPath, configured);
        _azureStorage = azureStorage;
        _logger = logger;
    }

    public async Task<ImageMigrationReport> MigrateAsync(
        bool dryRun = true,
        bool deleteVerifiedSource = false,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(_localDirectory))
        {
            return new ImageMigrationReport(dryRun, 0, 0, 0, 0, 0, []);
        }

        var files = Directory.EnumerateFiles(_localDirectory)
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var uploaded = 0;
        var skipped = 0;
        var deleted = 0;
        var errors = new List<string>();

        foreach (var filePath in files)
        {
            ct.ThrowIfCancellationRequested();
            var fileName = Path.GetFileName(filePath);

            try
            {
                var safeRef = ParcelImageStorageHelper.SanitizeImageReference(fileName);
                ParcelImageStorageHelper.ValidateAndNormalizeExtension(safeRef);

                if (await _azureStorage.ExistsAsync(safeRef, ct))
                {
                    skipped++;
                    continue;
                }

                if (dryRun)
                {
                    uploaded++;
                    continue;
                }

                var localInfo = new FileInfo(filePath);
                await using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
                {
                    await _azureStorage.UploadNamedBlobAsync(safeRef, stream, ct);
                }

                var meta = await _azureStorage.GetMetadataAsync(safeRef, ct);
                if (!meta.Exists || meta.SizeBytes != localInfo.Length)
                {
                    errors.Add($"{safeRef}: Post-upload verification failed (exists={meta.Exists}, size={meta.SizeBytes}, expected={localInfo.Length}).");
                    continue;
                }

                uploaded++;
                if (deleteVerifiedSource)
                {
                    File.Delete(filePath);
                    deleted++;
                }
            }
            catch (Exception ex)
            {
                errors.Add($"{fileName}: {ex.Message}");
                _logger.LogWarning(ex, "Image migration failed for {FileName}", fileName);
            }
        }

        return new ImageMigrationReport(
            dryRun,
            files.Count,
            uploaded,
            skipped,
            deleted,
            errors.Count,
            errors);
    }

    public static async Task<int> RunFromCommandLineAsync(IServiceProvider services, string[] args)
    {
        var dryRun = args.Contains("--dry-run", StringComparer.OrdinalIgnoreCase);
        var deleteVerified = !dryRun && args.Contains("--delete-verified-source", StringComparer.OrdinalIgnoreCase);

        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<ParcelImageMigrator>>();

        try
        {
            var opts = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ConveyorVisionOptions>>();
            var env = scope.ServiceProvider.GetRequiredService<IWebHostEnvironment>();
            var azureLogger = scope.ServiceProvider.GetRequiredService<ILogger<AzureBlobParcelImageStorage>>();
            var azureStorage = new AzureBlobParcelImageStorage(opts, azureLogger);
            var migrator = new ParcelImageMigrator(opts, env, azureStorage, logger);

            var report = await migrator.MigrateAsync(dryRun, deleteVerified);
            logger.LogInformation(
                "Image migration complete (DryRun={DryRun}): Total={Total}, Uploaded={Uploaded}, Skipped={Skipped}, Deleted={Deleted}, Failed={Failed}",
                report.DryRun,
                report.TotalLocalFiles,
                report.UploadedAndVerified,
                report.SkippedAlreadyExists,
                report.DeletedSourceFiles,
                report.FailedCount);

            foreach (var err in report.Errors)
            {
                logger.LogError("Migration error: {Error}", err);
            }

            return report.FailedCount == 0 ? 0 : 1;
        }
        catch (Exception ex)
        {
            logger.LogError("Image migration aborted ({ExceptionType}): {Message}", ex.GetType().Name, ex.Message);
            return 2;
        }
    }
}

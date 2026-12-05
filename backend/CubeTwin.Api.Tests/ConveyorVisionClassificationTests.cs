using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CubeTwin.Api.Tests;

public class ConveyorVisionClassificationTests
{
    private static CubeTwinDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CubeTwinDbContext(options);
    }

    private sealed class StubStorageService : IImageStorageService
    {
        private readonly Dictionary<string, byte[]> _files = new();

        public async Task<string> SaveImageAsync(Stream content, string originalFileName, CancellationToken cancellationToken = default)
        {
            using var ms = new MemoryStream();
            await content.CopyToAsync(ms, cancellationToken);
            var key = $"{Guid.NewGuid():N}{Path.GetExtension(originalFileName)}";
            _files[key] = ms.ToArray();
            return key;
        }

        public Task<Stream?> OpenReadAsync(string imageReference, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<Stream?>(_files.TryGetValue(imageReference, out var data) ? new MemoryStream(data) : null);
        }

        public bool Exists(string imageReference) => _files.ContainsKey(imageReference);

        public Task DeleteAsync(string imageReference, CancellationToken cancellationToken = default)
        {
            _files.Remove(imageReference);
            return Task.CompletedTask;
        }

        public string GetContentType(string imageReference) => "image/jpeg";
    }

    private sealed class StubDetectionService(bool modelAvailable) : IParcelDetectionService
    {
        public DetectionResultDto AnalyzeImage(byte[] imageBytes, ProcessParcelImageRequest? request = null)
        {
            if (!modelAvailable)
            {
                return new DetectionResultDto
                {
                    ModelAvailable = false,
                    StatusMessage = "YOLO ONNX model weights not found.",
                    ImageWidthPx = 640,
                    ImageHeightPx = 480,
                    RequiresManualHeight = true
                };
            }

            var parcelBox = new BoundingBoxDto("parcel", 0.91f, 100, 80, 300, 200, false);
            var refBox = new BoundingBoxDto("reference_card", 0.95f, 20, 20, 85.6f, 54f, true);
            return new DetectionResultDto
            {
                ModelAvailable = true,
                StatusMessage = "Length and width estimated in mm from 2D scale calibration.",
                ImageWidthPx = 640,
                ImageHeightPx = 480,
                ParcelBox = parcelBox,
                ReferenceBox = refBox,
                Detections = [parcelBox, refBox],
                MetresPerPixel = 0.0010m,
                EstimatedLengthM = 0.300m,
                EstimatedWidthM = 0.200m,
                EstimatedHeightM = null,
                RequiresManualHeight = true,
                ConfidenceScore = 0.91m
            };
        }
    }

    [Fact]
    public async Task Scenario1_ManualRegistration_IsManualAndLoadPlannerReady()
    {
        await using var db = CreateInMemoryDb();
        var service = new ParcelRegistrationService(
            db,
            new StubStorageService(),
            new ParcelDimensionService(),
            new StubDetectionService(false));

        var created = await service.RegisterManualAsync(new ManualParcelRegistrationRequest
        {
            Name = "Manual Box",
            Category = "Standard Box",
            LengthM = 0.300m,
            WidthM = 0.200m,
            HeightM = 0.150m,
            WeightKg = 10m
        });

        Assert.Equal(RegistrationMethod.MANUAL, created.RegistrationMethod);
        Assert.Equal(MeasurementStatus.MANUAL, created.MeasurementStatus);
        Assert.False(created.AiDetected);
        Assert.True(created.ReadyForLoadPlanner);
        Assert.Null(created.ConfidenceScore);

        var dashboard = await service.GetDashboardAsync();
        Assert.Equal(1, dashboard.TotalParcels);
        Assert.Equal(1, dashboard.ManualParcels);
        Assert.Equal(0, dashboard.ImageProcessedParcels);
    }

    [Fact]
    public async Task Scenario2_ImageUploadWithManualMeasurement_PreservesImageAndReportsAiDetectedFalse()
    {
        await using var db = CreateInMemoryDb();
        var storage = new StubStorageService();
        var service = new ParcelRegistrationService(
            db,
            storage,
            new ParcelDimensionService(),
            new StubDetectionService(modelAvailable: false));

        await using var img = new MemoryStream([1, 2, 3, 4]);
        var draft = await service.CreateImageDraftAsync(img, "box.jpg", "Uploaded Box", "Standard Box", null, null, false);
        Assert.Equal(RegistrationMethod.IMAGE, draft.RegistrationMethod);
        Assert.Equal(MeasurementStatus.PENDING, draft.MeasurementStatus);
        Assert.NotNull(draft.ImageReference);

        // Attempt processing while ONNX model is unavailable
        var processed = await service.ProcessImageAsync(draft.Id, null);
        Assert.NotNull(processed);
        Assert.False(processed.AiDetected);
        Assert.Null(processed.ConfidenceScore);
        Assert.Equal(MeasurementStatus.PENDING, processed.MeasurementStatus);

        // User manually enters dimensions and explicitly verifies
        var verified = await service.VerifyMeasurementsAsync(draft.Id, new VerifyParcelMeasurementsRequest
        {
            LengthM = 0.300m,
            WidthM = 0.200m,
            HeightM = 0.150m,
            WeightKg = 10m,
            ConfirmVerification = true
        });

        Assert.NotNull(verified);
        Assert.Equal(RegistrationMethod.IMAGE, verified.RegistrationMethod);
        Assert.Equal(MeasurementStatus.VERIFIED, verified.MeasurementStatus);
        Assert.False(verified.AiDetected);
        Assert.Null(verified.ConfidenceScore);
        Assert.Equal(draft.ImageReference, verified.ImageReference);
        Assert.True(verified.ReadyForLoadPlanner);

        // Re-fetch from DB (simulating page refresh) and check dashboard counts
        var reloaded = await service.GetByIdAsync(draft.Id);
        Assert.NotNull(reloaded);
        Assert.False(reloaded.AiDetected);
        Assert.Equal(MeasurementStatus.VERIFIED, reloaded.MeasurementStatus);

        var dashboard = await service.GetDashboardAsync();
        Assert.Equal(1, dashboard.TotalParcels);
        Assert.Equal(0, dashboard.ImageProcessedParcels);
        Assert.Equal(1, dashboard.VerifiedParcels);
        Assert.Equal(1, dashboard.LoadPlannerReadyCount);
    }

    [Fact]
    public async Task Scenario3_ImageUploadWithSuccessfulAiDetection_ReportsAiDetectedTrueAndCountsInDashboard()
    {
        await using var db = CreateInMemoryDb();
        var storage = new StubStorageService();
        var service = new ParcelRegistrationService(
            db,
            storage,
            new ParcelDimensionService(),
            new StubDetectionService(modelAvailable: true));

        await using var img = new MemoryStream([1, 2, 3, 4]);
        var draft = await service.CreateImageDraftAsync(img, "ai-box.jpg", "AI Box", "Electronics", null, null, false);

        var processed = await service.ProcessImageAsync(draft.Id, null);
        Assert.NotNull(processed);
        Assert.True(processed.AiDetected);
        Assert.Equal(0.91m, processed.ConfidenceScore);
        Assert.Equal(MeasurementStatus.ESTIMATED, processed.MeasurementStatus);
        Assert.Equal(0.300m, processed.LengthM);
        Assert.Equal(0.200m, processed.WidthM);
        Assert.False(processed.ReadyForLoadPlanner);

        var verified = await service.VerifyMeasurementsAsync(draft.Id, new VerifyParcelMeasurementsRequest
        {
            LengthM = 0.300m,
            WidthM = 0.200m,
            HeightM = 0.150m,
            WeightKg = 8m,
            ConfirmVerification = true
        });

        Assert.NotNull(verified);
        Assert.True(verified.AiDetected);
        Assert.Equal(MeasurementStatus.VERIFIED, verified.MeasurementStatus);
        Assert.True(verified.ReadyForLoadPlanner);

        var dashboard = await service.GetDashboardAsync();
        Assert.Equal(1, dashboard.TotalParcels);
        Assert.Equal(1, dashboard.ImageProcessedParcels);
        Assert.Equal(1, dashboard.VerifiedParcels);
        Assert.Equal(1, dashboard.LoadPlannerReadyCount);
    }
}

using CubeTwin.Api.DTOs;
using CubeTwin.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenCvSharp;
using Xunit;

namespace CubeTwin.Api.Tests;

public class VisionPipelineTests
{
    private sealed class StubHostEnvironment(string contentRootPath) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "CubeTwin.Api";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = contentRootPath;
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class RecordingImageProcessingService(int expectedW, int expectedH) : IImageProcessingService
    {
        public int? ObservedTargetWidth { get; private set; }
        public int? ObservedTargetHeight { get; private set; }

        public (int Width, int Height) GetImageDimensions(byte[] imageBytes) => (expectedW, expectedH);

        public PreprocessedImageResult PreprocessForYolo(byte[] imageBytes, int targetWidth, int targetHeight)
        {
            ObservedTargetWidth = targetWidth;
            ObservedTargetHeight = targetHeight;
            return new PreprocessedImageResult(
                OriginalWidth: 800,
                OriginalHeight: 600,
                TensorWidth: targetWidth,
                TensorHeight: targetHeight,
                ScaleX: 800f / targetWidth,
                ScaleY: 600f / targetHeight,
                NchwTensor: new float[3 * targetWidth * targetHeight]);
        }

        public ContourMetricsResult ExtractParcelContourMetrics(byte[] imageBytes, BoundingBoxDto parcelBox)
            => new(false, null, null);
    }

    private sealed class StubOnnxService(bool available, List<BoundingBoxDto>? boxes = null) : IOnnxInferenceService
    {
        public bool IsModelAvailable => available;
        public string ModelStatusMessage => available ? "Loaded" : "Missing";
        public List<BoundingBoxDto> Detect(PreprocessedImageResult image) => boxes ?? [];
    }

    private static byte[] CreateSyntheticPngWithBackgroundAndParcel()
    {
        using var mat = new Mat(400, 600, MatType.CV_8UC3, new Scalar(240, 240, 240));
        // Large background/ruler rectangle outside the parcel ROI (width 520, height 80)
        Cv2.Rectangle(mat, new Rect(20, 20, 520, 80), new Scalar(30, 30, 30), thickness: -1);
        // Parcel rectangle inside ROI (x: 150..350 -> 200px, y: 180..300 -> 120px)
        Cv2.Rectangle(mat, new Rect(150, 180, 200, 120), new Scalar(80, 120, 180), thickness: -1);
        Cv2.ImEncode(".png", mat, out var buf);
        return buf;
    }

    private static byte[] CreateBlankPng()
    {
        using var mat = new Mat(300, 300, MatType.CV_8UC3, new Scalar(200, 200, 200));
        Cv2.ImEncode(".png", mat, out var buf);
        return buf;
    }

    [Fact]
    public void ParcelDetectionService_UsesConfiguredInputDimensions()
    {
        var opts = Options.Create(new ConveyorVisionOptions
        {
            InputWidth = 320,
            InputHeight = 320
        });
        var imgProc = new RecordingImageProcessingService(800, 600);
        var onnx = new StubOnnxService(available: true, boxes:
        [
            new BoundingBoxDto("parcel", 0.9f, 100, 100, 200, 150, false),
            new BoundingBoxDto("reference_card", 0.95f, 20, 20, 85.6f, 54f, true)
        ]);
        var service = new ParcelDetectionService(imgProc, onnx, new ScaleCalibrationService(opts), opts);

        var result = service.AnalyzeImage([1, 2, 3]);

        Assert.True(result.ModelAvailable);
        Assert.Equal(320, imgProc.ObservedTargetWidth);
        Assert.Equal(320, imgProc.ObservedTargetHeight);
    }

    [Fact]
    public void ImageProcessingService_ExtractsParcelRoiContour_AndIgnoresLargerBackgroundContour()
    {
        var imgBytes = CreateSyntheticPngWithBackgroundAndParcel();
        var service = new ImageProcessingService();

        // YOLO parcel box around the 200x120 parcel (ignoring the 520x80 background rectangle at y=20)
        var parcelBox = new BoundingBoxDto("parcel", 0.92f, 140, 170, 220, 140, false);
        var metrics = service.ExtractParcelContourMetrics(imgBytes, parcelBox);

        Assert.NotNull(metrics.WidthPx);
        Assert.NotNull(metrics.HeightPx);
        // Should match ~200x120 parcel, NOT the 520px background rectangle
        Assert.InRange(metrics.WidthPx!.Value, 190, 210);
        Assert.InRange(metrics.HeightPx!.Value, 110, 130);
    }

    [Fact]
    public void ImageProcessingService_BlankRoi_ReturnsNullSoCalibrationFallsBackToYoloBox()
    {
        var blankBytes = CreateBlankPng();
        var imgProc = new ImageProcessingService();
        var parcelBox = new BoundingBoxDto("parcel", 0.88f, 50, 50, 200, 100, false);
        var refBox = new BoundingBoxDto("calibration_marker", 0.94f, 10, 10, 100, 100, true);

        var contour = imgProc.ExtractParcelContourMetrics(blankBytes, parcelBox);
        Assert.Null(contour.WidthPx);
        Assert.Null(contour.HeightPx);

        var calibration = new ScaleCalibrationService(Options.Create(new ConveyorVisionOptions()))
            .Calibrate(parcelBox, refBox, null, contour.WidthPx, contour.HeightPx);

        Assert.Equal(1.0m, calibration.MmPerPixel);
        Assert.Equal(200.0m, calibration.EstimatedLengthMm);
        Assert.Equal(100.0m, calibration.EstimatedWidthMm);
        Assert.Null(calibration.EstimatedHeightMm);
        Assert.True(calibration.RequiresManualHeight);
    }

    [Fact]
    public void OnnxInferenceService_MissingModel_ReportsClearDiagnosticWithoutFabricating()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"cubetwin-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var opts = Options.Create(new ConveyorVisionOptions
            {
                ModelPath = "Models/yolov8n-parcel.onnx"
            });
            using var onnx = new OnnxInferenceService(
                opts,
                new StubHostEnvironment(tempRoot),
                NullLogger<OnnxInferenceService>.Instance);

            Assert.False(onnx.IsModelAvailable);
            Assert.Contains("Models/yolov8n-parcel.onnx", onnx.ModelStatusMessage);
            Assert.Contains(tempRoot, onnx.ModelStatusMessage);

            var imgBytes = CreateBlankPng();
            var detection = new ParcelDetectionService(
                new ImageProcessingService(),
                onnx,
                new ScaleCalibrationService(opts),
                opts);

            var result = detection.AnalyzeImage(imgBytes);
            Assert.False(result.ModelAvailable);
            Assert.Empty(result.Detections);
            Assert.Null(result.EstimatedLengthM);
            Assert.Null(result.EstimatedWidthM);
            Assert.Null(result.EstimatedHeightM);
            Assert.True(result.RequiresManualHeight);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    private sealed class StubPythonVisionClient(DetectionResultDto? response) : IPythonVisionClient
    {
        public Task<(bool Available, string Message)> CheckHealthAsync(CancellationToken ct = default)
            => Task.FromResult((response is not null, response is not null ? "Online" : "Offline"));

        public Task<DetectionResultDto?> EstimateAsync(
            byte[] imageBytes,
            string fileName,
            ProcessParcelImageRequest? request,
            CancellationToken ct = default)
            => Task.FromResult(response);
    }

    [Fact]
    public async Task ParcelDetectionService_AnalyzeImageAsync_UsesPythonVisionResultWhenAvailable()
    {
        var opts = Options.Create(new ConveyorVisionOptions());
        var expected = new DetectionResultDto
        {
            ModelAvailable = true,
            ModelUsed = "IDEA-Research/grounding-dino-tiny + depth-anything/Depth-Anything-V2-Metric-Indoor-Small-hf",
            StatusMessage = "Estimated from pretrained models.",
            ImageWidthPx = 640,
            ImageHeightPx = 480,
            EstimatedLengthM = 0.300m,
            EstimatedWidthM = 0.200m,
            EstimatedHeightM = 0.150m,
            RequiresManualHeight = true,
            ConfidenceScore = 0.89m
        };

        var service = new ParcelDetectionService(
            new ImageProcessingService(),
            new StubOnnxService(false),
            new ScaleCalibrationService(opts),
            opts,
            new StubPythonVisionClient(expected));

        var actual = await service.AnalyzeImageAsync(CreateBlankPng(), "parcel.png");
        Assert.True(actual.ModelAvailable);
        Assert.Equal(0.300m, actual.EstimatedLengthM);
        Assert.Equal(0.200m, actual.EstimatedWidthM);
        Assert.Equal(0.150m, actual.EstimatedHeightM);
        Assert.Contains("grounding-dino-tiny", actual.ModelUsed);
    }

    [Fact]
    public async Task ParcelDetectionService_AnalyzeImageAsync_ReportsUnavailableWhenServiceOffline()
    {
        var opts = Options.Create(new ConveyorVisionOptions
        {
            InferenceServiceUrl = "http://127.0.0.1:8001"
        });
        var service = new ParcelDetectionService(
            new ImageProcessingService(),
            new StubOnnxService(false),
            new ScaleCalibrationService(opts),
            opts,
            new StubPythonVisionClient(null));

        var actual = await service.AnalyzeImageAsync(CreateBlankPng(), "parcel.png");
        Assert.False(actual.ModelAvailable);
        Assert.Null(actual.EstimatedLengthM);
        Assert.Null(actual.EstimatedWidthM);
        Assert.Null(actual.EstimatedHeightM);
        Assert.Contains("unavailable", actual.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ScaleCalibrationService_CalibratesWithRulerAndCardReferences()
    {
        var calibration = new ScaleCalibrationService(Options.Create(new ConveyorVisionOptions()));
        var parcelBox = new BoundingBoxDto("parcel", 0.9f, 0, 0, 300, 200, false);

        // Ruler = 300 mm over 600 px -> 0.5 mm/px -> parcel = 150 mm x 100 mm
        var rulerBox = new BoundingBoxDto("ruler", 0.95f, 0, 0, 600, 40, true);
        var rulerResult = calibration.Calibrate(parcelBox, rulerBox, null, null, null);
        Assert.Equal(0.5m, rulerResult.MmPerPixel);
        Assert.Equal(150.0m, rulerResult.EstimatedLengthMm);
        Assert.Equal(100.0m, rulerResult.EstimatedWidthMm);
        Assert.Null(rulerResult.EstimatedHeightMm);

        // Reference card = 85.6 mm over 85.6 px -> 1.0 mm/px -> parcel = 300 mm x 200 mm
        var cardBox = new BoundingBoxDto("reference_card", 0.95f, 0, 0, 85.6f, 54f, true);
        var cardResult = calibration.Calibrate(parcelBox, cardBox, null, null, null);
        Assert.Equal(1.0m, cardResult.MmPerPixel);
        Assert.Equal(300.0m, cardResult.EstimatedLengthMm);
        Assert.Equal(200.0m, cardResult.EstimatedWidthMm);
        Assert.Null(cardResult.EstimatedHeightMm);
    }
}

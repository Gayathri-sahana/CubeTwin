using CubeTwin.Api.DTOs;
using Microsoft.Extensions.Options;

namespace CubeTwin.Api.Services;

public interface IParcelDetectionService
{
    DetectionResultDto AnalyzeImage(byte[] imageBytes, ProcessParcelImageRequest? request = null);
    Task<DetectionResultDto> AnalyzeImageAsync(
        byte[] imageBytes,
        string fileName,
        ProcessParcelImageRequest? request = null,
        CancellationToken ct = default)
        => Task.FromResult(AnalyzeImage(imageBytes, request));
}

public class ParcelDetectionService : IParcelDetectionService
{
    private readonly IImageProcessingService _imageProcessing;
    private readonly IOnnxInferenceService _onnxInference;
    private readonly IScaleCalibrationService _scaleCalibration;
    private readonly ConveyorVisionOptions _options;
    private readonly IPythonVisionClient? _pythonVision;

    public ParcelDetectionService(
        IImageProcessingService imageProcessing,
        IOnnxInferenceService onnxInference,
        IScaleCalibrationService scaleCalibration,
        IOptions<ConveyorVisionOptions> options,
        IPythonVisionClient? pythonVision = null)
    {
        _imageProcessing = imageProcessing;
        _onnxInference = onnxInference;
        _scaleCalibration = scaleCalibration;
        _options = options.Value;
        _pythonVision = pythonVision;
    }

    public async Task<DetectionResultDto> AnalyzeImageAsync(
        byte[] imageBytes,
        string fileName,
        ProcessParcelImageRequest? request = null,
        CancellationToken ct = default)
    {
        if (_pythonVision is not null)
        {
            var aiResult = await _pythonVision.EstimateAsync(imageBytes, fileName, request, ct);
            if (aiResult is not null)
                return aiResult;
        }

        var (w, h) = _imageProcessing.GetImageDimensions(imageBytes);
        return new DetectionResultDto
        {
            ModelAvailable = false,
            ModelUsed = "Python AI Inference Service (Grounding DINO Tiny + Depth Anything V2 + OpenCV)",
            StatusMessage = $"Python AI inference service is unavailable at '{_options.InferenceServiceUrl}'. Start it with: cd CubeTwin/vision-service && uvicorn app:app --host 127.0.0.1 --port 8001 (or enter measurements manually).",
            Warnings = ["Python AI inference service unreachable; no measurements were estimated."],
            ImageWidthPx = w,
            ImageHeightPx = h,
            RequiresManualHeight = true
        };
    }

    public DetectionResultDto AnalyzeImage(byte[] imageBytes, ProcessParcelImageRequest? request = null)
    {
        if (!_onnxInference.IsModelAvailable)
        {
            var (w, h) = _imageProcessing.GetImageDimensions(imageBytes);
            return new DetectionResultDto
            {
                ModelAvailable = false,
                ModelUsed = "Python AI Inference Service (Grounding DINO Tiny + Depth Anything V2 + OpenCV)",
                StatusMessage = _onnxInference.ModelStatusMessage,
                ImageWidthPx = w,
                ImageHeightPx = h,
                RequiresManualHeight = true
            };
        }

        var preprocessed = _imageProcessing.PreprocessForYolo(
            imageBytes,
            _options.InputWidth,
            _options.InputHeight);

        var detections = _onnxInference.Detect(preprocessed);

        var parcelBox = detections
            .Where(d => !d.IsReferenceObject)
            .OrderByDescending(d => d.Confidence)
            .FirstOrDefault();

        var referenceBox = detections
            .Where(d => d.IsReferenceObject &&
                        (string.IsNullOrWhiteSpace(request?.ReferenceObjectType) ||
                         string.Equals(d.Label, request.ReferenceObjectType, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(d => d.Confidence)
            .FirstOrDefault();

        var contour = parcelBox is not null
            ? _imageProcessing.ExtractParcelContourMetrics(imageBytes, parcelBox)
            : new ContourMetricsResult(false, null, null);

        var overrideRefWidthMm = request?.ReferenceWidthM is > 0
            ? MeasurementUnitConverter.MetresToMm(request.ReferenceWidthM.Value)
            : (decimal?)null;

        var calibration = _scaleCalibration.Calibrate(
            parcelBox,
            referenceBox,
            overrideRefWidthMm,
            contour.WidthPx,
            contour.HeightPx);

        return new DetectionResultDto
        {
            ModelAvailable = true,
            StatusMessage = calibration.Notes,
            ImageWidthPx = preprocessed.OriginalWidth,
            ImageHeightPx = preprocessed.OriginalHeight,
            ParcelBox = parcelBox,
            ReferenceBox = referenceBox,
            Detections = detections,
            MetresPerPixel = calibration.MmPerPixel.HasValue
                ? Math.Round(MeasurementUnitConverter.MmToMetres(calibration.MmPerPixel.Value), 6, MidpointRounding.AwayFromZero)
                : null,
            EstimatedLengthM = calibration.EstimatedLengthMm.HasValue
                ? Math.Round(MeasurementUnitConverter.MmToMetres(calibration.EstimatedLengthMm.Value), 4, MidpointRounding.AwayFromZero)
                : null,
            EstimatedWidthM = calibration.EstimatedWidthMm.HasValue
                ? Math.Round(MeasurementUnitConverter.MmToMetres(calibration.EstimatedWidthMm.Value), 4, MidpointRounding.AwayFromZero)
                : null,
            EstimatedHeightM = calibration.EstimatedHeightMm.HasValue
                ? Math.Round(MeasurementUnitConverter.MmToMetres(calibration.EstimatedHeightMm.Value), 4, MidpointRounding.AwayFromZero)
                : null,
            RequiresManualHeight = calibration.RequiresManualHeight,
            ConfidenceScore = parcelBox is not null ? (decimal)Math.Round(parcelBox.Confidence, 4) : null,
            PerspectiveCorrected = contour.PerspectiveCorrected
        };
    }
}

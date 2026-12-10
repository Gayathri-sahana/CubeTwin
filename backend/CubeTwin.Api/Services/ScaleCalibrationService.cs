using CubeTwin.Api.DTOs;
using Microsoft.Extensions.Options;

namespace CubeTwin.Api.Services;

public record ScaleCalibrationResult(
    decimal? MmPerPixel,
    decimal? EstimatedLengthMm,
    decimal? EstimatedWidthMm,
    decimal? EstimatedHeightMm,
    bool RequiresManualHeight,
    string Notes);

public interface IScaleCalibrationService
{
    ScaleCalibrationResult Calibrate(
        BoundingBoxDto? parcelBox,
        BoundingBoxDto? referenceBox,
        decimal? overrideReferenceWidthMm,
        double? contourWidthPx,
        double? contourHeightPx);
}

/// <summary>
/// Converts pixel bounding boxes into real-world millimetre estimates using a
/// detected reference object. Never fabricates height from a single 2D top-down view.
/// </summary>
public class ScaleCalibrationService : IScaleCalibrationService
{
    private readonly ConveyorVisionOptions _options;

    public ScaleCalibrationService(IOptions<ConveyorVisionOptions> options)
    {
        _options = options.Value;
    }

    public ScaleCalibrationResult Calibrate(
        BoundingBoxDto? parcelBox,
        BoundingBoxDto? referenceBox,
        decimal? overrideReferenceWidthMm,
        double? contourWidthPx,
        double? contourHeightPx)
    {
        if (parcelBox is null)
        {
            return new ScaleCalibrationResult(
                MmPerPixel: null,
                EstimatedLengthMm: null,
                EstimatedWidthMm: null,
                EstimatedHeightMm: null,
                RequiresManualHeight: true,
                Notes: "No parcel boundary detected. Enter dimensions manually.");
        }

        if (referenceBox is null)
        {
            return new ScaleCalibrationResult(
                MmPerPixel: null,
                EstimatedLengthMm: null,
                EstimatedWidthMm: null,
                EstimatedHeightMm: null,
                RequiresManualHeight: true,
                Notes: "Parcel detected, but no reference object (ruler/card/marker) was detected for scale calibration.");
        }

        decimal? knownRefWidthMm = overrideReferenceWidthMm;
        if (knownRefWidthMm is null && _options.ReferenceWidthsMm.TryGetValue(referenceBox.Label, out var configuredWidth))
        {
            knownRefWidthMm = configuredWidth;
        }

        var refPixels = (decimal)Math.Max(referenceBox.Width, referenceBox.Height);
        if (knownRefWidthMm is null || knownRefWidthMm <= 0 || refPixels <= 0)
        {
            return new ScaleCalibrationResult(
                MmPerPixel: null,
                EstimatedLengthMm: null,
                EstimatedWidthMm: null,
                EstimatedHeightMm: null,
                RequiresManualHeight: true,
                Notes: "Reference object dimensions are unknown; cannot calibrate pixel-to-mm scale.");
        }

        var mmPerPixel = Math.Round(knownRefWidthMm.Value / refPixels, 6, MidpointRounding.AwayFromZero);

        var parcelPxLength = contourWidthPx is > 0
            ? (decimal)contourWidthPx.Value
            : (decimal)Math.Max(parcelBox.Width, parcelBox.Height);
        var parcelPxWidth = contourHeightPx is > 0
            ? (decimal)contourHeightPx.Value
            : (decimal)Math.Min(parcelBox.Width, parcelBox.Height);

        var estimatedLengthMm = Math.Round(parcelPxLength * mmPerPixel, 1, MidpointRounding.AwayFromZero);
        var estimatedWidthMm = Math.Round(parcelPxWidth * mmPerPixel, 1, MidpointRounding.AwayFromZero);

        // A single 2D image cannot determine height reliably; never fabricate it.
        return new ScaleCalibrationResult(
            MmPerPixel: mmPerPixel,
            EstimatedLengthMm: estimatedLengthMm,
            EstimatedWidthMm: estimatedWidthMm,
            EstimatedHeightMm: null,
            RequiresManualHeight: true,
            Notes: "Length and width estimated in mm from 2D scale calibration. Height requires a side view or manual input.");
    }
}

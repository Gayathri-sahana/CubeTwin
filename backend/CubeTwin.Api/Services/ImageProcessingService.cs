using CubeTwin.Api.DTOs;
using OpenCvSharp;

namespace CubeTwin.Api.Services;

public record PreprocessedImageResult(
    int OriginalWidth,
    int OriginalHeight,
    int TensorWidth,
    int TensorHeight,
    float ScaleX,
    float ScaleY,
    float[] NchwTensor);

public record ContourMetricsResult(
    bool PerspectiveCorrected,
    double? WidthPx,
    double? HeightPx);

public interface IImageProcessingService
{
    PreprocessedImageResult PreprocessForYolo(byte[] imageBytes, int targetWidth, int targetHeight);
    ContourMetricsResult ExtractParcelContourMetrics(byte[] imageBytes, BoundingBoxDto parcelBox);
    (int Width, int Height) GetImageDimensions(byte[] imageBytes);
}

/// <summary>
/// Uses OpenCV (OpenCvSharp4) to decode uploaded parcel photographs,
/// prepare RGB NCHW tensors for ONNX YOLO inference, and extract parcel contours
/// strictly within the YOLO-detected parcel ROI.
/// </summary>
public class ImageProcessingService : IImageProcessingService
{
    public (int Width, int Height) GetImageDimensions(byte[] imageBytes)
    {
        using var mat = Cv2.ImDecode(imageBytes, ImreadModes.Color);
        if (mat.Empty())
            throw new InvalidOperationException("Could not decode the uploaded image.");

        return (mat.Width, mat.Height);
    }

    public PreprocessedImageResult PreprocessForYolo(byte[] imageBytes, int targetWidth, int targetHeight)
    {
        if (targetWidth <= 0 || targetHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(targetWidth), "Model input dimensions must be positive.");

        using var src = Cv2.ImDecode(imageBytes, ImreadModes.Color);
        if (src.Empty())
            throw new InvalidOperationException("Could not decode the uploaded image.");

        var origW = src.Width;
        var origH = src.Height;

        using var resized = new Mat();
        Cv2.Resize(src, resized, new Size(targetWidth, targetHeight), 0, 0, InterpolationFlags.Linear);

        using var rgb = new Mat();
        Cv2.CvtColor(resized, rgb, ColorConversionCodes.BGR2RGB);

        var tensor = new float[3 * targetHeight * targetWidth];
        var planeSize = targetHeight * targetWidth;

        // Convert HWC uint8 BGR->RGB to NCHW float32 normalized [0..1].
        for (var y = 0; y < targetHeight; y++)
        {
            var rowOffset = y * targetWidth;
            for (var x = 0; x < targetWidth; x++)
            {
                var pixel = rgb.At<Vec3b>(y, x);
                var idx = rowOffset + x;
                tensor[idx] = pixel.Item0 / 255.0f;
                tensor[planeSize + idx] = pixel.Item1 / 255.0f;
                tensor[(2 * planeSize) + idx] = pixel.Item2 / 255.0f;
            }
        }

        return new PreprocessedImageResult(
            OriginalWidth: origW,
            OriginalHeight: origH,
            TensorWidth: targetWidth,
            TensorHeight: targetHeight,
            ScaleX: (float)origW / targetWidth,
            ScaleY: (float)origH / targetHeight,
            NchwTensor: tensor);
    }

    public ContourMetricsResult ExtractParcelContourMetrics(byte[] imageBytes, BoundingBoxDto parcelBox)
    {
        using var src = Cv2.ImDecode(imageBytes, ImreadModes.Color);
        if (src.Empty())
            throw new InvalidOperationException("Could not decode the uploaded image.");

        var x = Math.Clamp((int)Math.Floor(parcelBox.X), 0, Math.Max(0, src.Width - 1));
        var y = Math.Clamp((int)Math.Floor(parcelBox.Y), 0, Math.Max(0, src.Height - 1));
        var w = Math.Clamp((int)Math.Ceiling(parcelBox.Width), 0, src.Width - x);
        var h = Math.Clamp((int)Math.Ceiling(parcelBox.Height), 0, src.Height - y);

        if (w < 4 || h < 4)
            return new ContourMetricsResult(false, null, null);

        // Crop strictly to the YOLO-detected parcel ROI so background/ruler edges are ignored.
        using var roi = new Mat(src, new Rect(x, y, w, h));
        using var gray = new Mat();
        Cv2.CvtColor(roi, gray, ColorConversionCodes.BGR2GRAY);

        using var blurred = new Mat();
        Cv2.GaussianBlur(gray, blurred, new Size(5, 5), 0);

        using var edges = new Mat();
        Cv2.Canny(blurred, edges, 50, 150);

        Cv2.FindContours(edges, out var contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        if (contours.Length == 0)
            return new ContourMetricsResult(false, null, null);

        var minArea = Math.Max(100.0, w * h * 0.05);
        var largest = contours
            .Select(c => new { Contour = c, Area = Cv2.ContourArea(c) })
            .Where(c => c.Area >= minArea)
            .OrderByDescending(c => c.Area)
            .FirstOrDefault();

        if (largest is null)
            return new ContourMetricsResult(false, null, null);

        var rect = Cv2.MinAreaRect(largest.Contour);
        var longSide = Math.Max(rect.Size.Width, rect.Size.Height);
        var shortSide = Math.Min(rect.Size.Width, rect.Size.Height);
        if (longSide <= 0 || shortSide <= 0)
            return new ContourMetricsResult(false, null, null);

        return new ContourMetricsResult(
            PerspectiveCorrected: Math.Abs(rect.Angle) > 1.0f,
            WidthPx: longSide,
            HeightPx: shortSide);
    }
}

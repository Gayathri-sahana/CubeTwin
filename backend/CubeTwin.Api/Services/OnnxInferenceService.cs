using CubeTwin.Api.DTOs;
using Microsoft.Extensions.Options;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace CubeTwin.Api.Services;

public interface IOnnxInferenceService
{
    bool IsModelAvailable { get; }
    string ModelStatusMessage { get; }
    List<BoundingBoxDto> Detect(PreprocessedImageResult image);
}

/// <summary>
/// Loads and runs a YOLO ONNX model via Microsoft.ML.OnnxRuntime.
/// If model weights are not present at the configured ModelPath, reports unavailability
/// without fabricating synthetic detections.
/// </summary>
public sealed class OnnxInferenceService : IOnnxInferenceService, IDisposable
{
    private readonly ConveyorVisionOptions _options;
    private readonly string _resolvedModelPath;
    private readonly Lazy<InferenceSession?> _session;
    private readonly ILogger<OnnxInferenceService> _logger;
    private string? _loadError;

    public OnnxInferenceService(
        IOptions<ConveyorVisionOptions> options,
        IWebHostEnvironment env,
        ILogger<OnnxInferenceService> logger)
    {
        _options = options.Value;
        _logger = logger;
        _resolvedModelPath = Path.IsPathRooted(_options.ModelPath)
            ? _options.ModelPath
            : Path.Combine(env.ContentRootPath, _options.ModelPath);

        _session = new Lazy<InferenceSession?>(() =>
        {
            if (!File.Exists(_resolvedModelPath))
                return null;

            try
            {
                return new InferenceSession(_resolvedModelPath);
            }
            catch (Exception ex)
            {
                _loadError = ex.Message;
                _logger.LogError(ex, "Failed to load ONNX model at {ModelPath}", _resolvedModelPath);
                return null;
            }
        });
    }

    public bool IsModelAvailable => File.Exists(_resolvedModelPath) && _session.Value is not null;

    public string ModelStatusMessage => File.Exists(_resolvedModelPath)
        ? (_session.Value is not null
            ? $"Legacy local inference model loaded ({Path.GetFileName(_resolvedModelPath)})."
            : $"Local inference model file found at '{_options.ModelPath}', but failed to initialize InferenceSession: {_loadError ?? "incompatible model format"}.")
        : $"Local fallback model not configured at '{_options.ModelPath}' (resolved: '{_resolvedModelPath}'). Active inference uses the Python FastAPI service (Grounding DINO Tiny + Depth Anything V2 + OpenCV); manual measurement entry remains available.";

    public List<BoundingBoxDto> Detect(PreprocessedImageResult image)
    {
        var session = _session.Value;
        if (session is null)
            return [];

        var inputName = session.InputMetadata.Keys.First();
        var inputTensor = new DenseTensor<float>(
            image.NchwTensor,
            [1, 3, image.TensorHeight, image.TensorWidth]);

        using var results = session.Run([NamedOnnxValue.CreateFromTensor(inputName, inputTensor)]);
        var output = results.First().AsTensor<float>();
        var rawBoxes = ParseYoloOutput(output, image.ScaleX, image.ScaleY);
        return ApplyNms(rawBoxes, _options.IouThreshold);
    }

    private List<BoundingBoxDto> ParseYoloOutput(Tensor<float> output, float scaleX, float scaleY)
    {
        var dims = output.Dimensions;
        var detections = new List<BoundingBoxDto>();

        if (dims.Length != 3)
            return detections;

        // Supports standard YOLOv8 [1, 4+C, N] and [1, N, 4+C] layouts.
        var transposed = dims[1] < dims[2];
        var numBoxes = transposed ? dims[2] : dims[1];
        var stride = transposed ? dims[1] : dims[2];
        var numClasses = stride - 4;
        if (numClasses <= 0)
            return detections;

        for (var i = 0; i < numBoxes; i++)
        {
            var bestScore = 0f;
            var bestClass = -1;
            for (var c = 0; c < numClasses; c++)
            {
                var score = transposed ? output[0, 4 + c, i] : output[0, i, 4 + c];
                if (score > bestScore)
                {
                    bestScore = score;
                    bestClass = c;
                }
            }

            if (bestScore < _options.ConfidenceThreshold || bestClass < 0)
                continue;

            var cx = transposed ? output[0, 0, i] : output[0, i, 0];
            var cy = transposed ? output[0, 1, i] : output[0, i, 1];
            var w = transposed ? output[0, 2, i] : output[0, i, 2];
            var h = transposed ? output[0, 3, i] : output[0, i, 3];

            var label = bestClass < _options.ClassLabels.Length
                ? _options.ClassLabels[bestClass]
                : $"class_{bestClass}";

            var isReference = _options.ReferenceWidthsMm.ContainsKey(label);
            detections.Add(new BoundingBoxDto(
                Label: label,
                Confidence: bestScore,
                X: (cx - w / 2f) * scaleX,
                Y: (cy - h / 2f) * scaleY,
                Width: w * scaleX,
                Height: h * scaleY,
                IsReferenceObject: isReference));
        }

        return detections;
    }

    private static List<BoundingBoxDto> ApplyNms(List<BoundingBoxDto> boxes, float iouThreshold)
    {
        var sorted = boxes.OrderByDescending(b => b.Confidence).ToList();
        var kept = new List<BoundingBoxDto>();

        while (sorted.Count > 0)
        {
            var current = sorted[0];
            kept.Add(current);
            sorted.RemoveAt(0);
            sorted.RemoveAll(b => b.Label == current.Label && ComputeIoU(current, b) > iouThreshold);
        }

        return kept;
    }

    private static float ComputeIoU(BoundingBoxDto a, BoundingBoxDto b)
    {
        var x1 = Math.Max(a.X, b.X);
        var y1 = Math.Max(a.Y, b.Y);
        var x2 = Math.Min(a.X + a.Width, b.X + b.Width);
        var y2 = Math.Min(a.Y + a.Height, b.Y + b.Height);

        var interW = Math.Max(0, x2 - x1);
        var interH = Math.Max(0, y2 - y1);
        var interArea = interW * interH;
        var unionArea = (a.Width * a.Height) + (b.Width * b.Height) - interArea;
        return unionArea <= 0 ? 0 : interArea / unionArea;
    }

    public void Dispose()
    {
        if (_session.IsValueCreated)
            _session.Value?.Dispose();
    }
}

namespace CubeTwin.Api.Services;

/// <summary>
/// Configuration for Conveyor Vision image storage and YOLO ONNX model inference.
/// </summary>
public class ConveyorVisionOptions
{
    public const string SectionName = "ConveyorVision";

    /// <summary>
    /// Image storage provider: "Local" (default for local development) or "AzureBlob".
    /// </summary>
    public string StorageProvider { get; set; } = "Local";

    /// <summary>
    /// Directory where uploaded parcel images are stored when StorageProvider=Local (relative to ContentRootPath or absolute).
    /// </summary>
    public string StoragePath { get; set; } = "App_Data/conveyor-vision-images";

    /// <summary>
    /// Azure Blob Storage service URI (e.g. https://&lt;account&gt;.blob.core.windows.net) used with Managed Identity in production.
    /// </summary>
    public string? AzureBlobServiceUri { get; set; }

    /// <summary>
    /// Private Azure Blob container name for parcel images.
    /// </summary>
    public string AzureBlobContainerName { get; set; } = "parcel-images";

    /// <summary>
    /// Optional Azure Storage connection string for local Azurite/development testing only. Never hardcode production secrets.
    /// </summary>
    public string? AzureBlobConnectionString { get; set; }

    /// <summary>
    /// Optional User-Assigned Managed Identity Client ID for Azure Container Apps.
    /// </summary>
    public string? AzureManagedIdentityClientId { get; set; }

    /// <summary>
    /// Maximum allowed upload size in bytes (default: 10 MB).
    /// </summary>
    public long MaxUploadBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>
    /// Base URL of the isolated Python FastAPI pretrained inference service.
    /// </summary>
    public string InferenceServiceUrl { get; set; } = "http://127.0.0.1:8001";

    /// <summary>
    /// Optional shared API key sent via X-Vision-Api-Key header to the Python Vision service.
    /// </summary>
    public string? InferenceApiKey { get; set; }

    public int InferenceTimeoutSeconds { get; set; } = 120;

    /// <summary>
    /// Path to the YOLO ONNX model weights file (e.g. "Models/yolov8n-parcel.onnx").
    /// </summary>
    public string ModelPath { get; set; } = "Models/yolov8n-parcel.onnx";

    public int InputWidth { get; set; } = 640;
    public int InputHeight { get; set; } = 640;
    public float ConfidenceThreshold { get; set; } = 0.35f;
    public float IouThreshold { get; set; } = 0.45f;

    /// <summary>
    /// Class labels matching the ONNX model's output indices.
    /// </summary>
    public string[] ClassLabels { get; set; } = ["parcel", "reference_card", "ruler", "calibration_marker"];

    /// <summary>
    /// Known real-world reference object widths in millimetres keyed by class label.
    /// </summary>
    public Dictionary<string, decimal> ReferenceWidthsMm { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["reference_card"] = 85.6m,      // ISO/IEC 7810 ID-1 card width
        ["ruler"] = 300.0m,              // Standard 30 cm ruler
        ["calibration_marker"] = 100.0m  // 100 mm calibration square
    };
}

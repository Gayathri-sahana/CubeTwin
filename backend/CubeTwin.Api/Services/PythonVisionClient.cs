using System.Net.Http.Headers;
using System.Text.Json;
using CubeTwin.Api.DTOs;
using Microsoft.Extensions.Options;

namespace CubeTwin.Api.Services;

public interface IPythonVisionClient
{
    Task<(bool Available, string Message)> CheckHealthAsync(CancellationToken ct = default);
    Task<DetectionResultDto?> EstimateAsync(
        byte[] imageBytes,
        string fileName,
        ProcessParcelImageRequest? request,
        CancellationToken ct = default);
}

/// <summary>
/// HTTP client for the isolated Python FastAPI pretrained inference service
/// (Grounding DINO + Depth Anything V2 Metric + OpenCV).
/// </summary>
public class PythonVisionClient : IPythonVisionClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _http;
    private readonly ConveyorVisionOptions _options;
    private readonly ILogger<PythonVisionClient> _logger;

    public PythonVisionClient(
        HttpClient http,
        IOptions<ConveyorVisionOptions> options,
        ILogger<PythonVisionClient> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;

        if (!string.IsNullOrWhiteSpace(_options.InferenceServiceUrl))
        {
            _http.BaseAddress = new Uri(_options.InferenceServiceUrl.TrimEnd('/') + "/");
            _http.Timeout = TimeSpan.FromSeconds(Math.Max(10, _options.InferenceTimeoutSeconds));
        }
    }

    public async Task<(bool Available, string Message)> CheckHealthAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.InferenceServiceUrl))
            return (false, "Python AI inference service URL is not configured.");

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            using var response = await _http.GetAsync("health", cts.Token);
            if (!response.IsSuccessStatusCode)
                return (false, $"Python AI inference service returned HTTP {(int)response.StatusCode}.");

            var body = await response.Content.ReadAsStringAsync(cts.Token);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var status = root.TryGetProperty("status", out var statusProp) ? statusProp.GetString() : null;
            var loadError = root.TryGetProperty("loadError", out var errProp) ? errProp.GetString() : null;
            var modelsLoaded = root.TryGetProperty("modelsLoaded", out var loadedProp) && loadedProp.ValueKind == JsonValueKind.True;
            var device = root.TryGetProperty("device", out var devProp) ? devProp.GetString() : null;

            if (!string.IsNullOrWhiteSpace(loadError))
                return (false, $"Python AI inference service reported a model load error: {loadError}");

            if (!string.Equals(status, "ok", StringComparison.OrdinalIgnoreCase))
                return (false, $"Python AI inference service reported status '{status ?? "unknown"}'.");

            var deviceSuffix = string.IsNullOrWhiteSpace(device) ? "" : $" on {device}";
            var loadedSuffix = modelsLoaded ? "models loaded" : "models ready to load on first request";
            return (true, $"Python AI inference service is online{deviceSuffix} (Grounding DINO Tiny + Depth Anything V2 + OpenCV; {loadedSuffix}).");
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Python vision service health check failed");
            return (false, $"Python AI inference service is unavailable at {_options.InferenceServiceUrl}. Start it with: cd CubeTwin/vision-service && uvicorn app:app --host 127.0.0.1 --port 8001");
        }
    }

    public async Task<DetectionResultDto?> EstimateAsync(
        byte[] imageBytes,
        string fileName,
        ProcessParcelImageRequest? request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_options.InferenceServiceUrl))
            return null;

        try
        {
            using var form = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(imageBytes);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(fileContent, "file", string.IsNullOrWhiteSpace(fileName) ? "parcel.jpg" : fileName);

            if (!string.IsNullOrWhiteSpace(request?.ReferenceObjectType))
                form.Add(new StringContent(request.ReferenceObjectType), "referenceObjectType");

            if (request?.ReferenceWidthM is > 0)
            {
                var refWidthMm = MeasurementUnitConverter.MetresToMm(request.ReferenceWidthM.Value);
                form.Add(new StringContent(refWidthMm.ToString(System.Globalization.CultureInfo.InvariantCulture)), "referenceWidthMm");
            }

            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "estimate")
            {
                Content = form
            };
            if (!string.IsNullOrWhiteSpace(_options.InferenceApiKey))
            {
                httpRequest.Headers.Add("X-Vision-Api-Key", _options.InferenceApiKey.Trim());
            }

            using var response = await _http.SendAsync(httpRequest, ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Python vision service returned status {StatusCode}", response.StatusCode);
                return null;
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            var raw = JsonSerializer.Deserialize<PythonEstimateResponse>(json, JsonOptions);
            if (raw is null)
                return null;

            return new DetectionResultDto
            {
                ModelAvailable = raw.ModelAvailable,
                ModelUsed = raw.ModelUsed,
                StatusMessage = raw.StatusMessage,
                Warnings = raw.Warnings,
                ImageWidthPx = raw.ImageWidthPx,
                ImageHeightPx = raw.ImageHeightPx,
                ParcelBox = raw.ParcelBox,
                ReferenceBox = raw.ReferenceBox,
                Detections = raw.Detections,
                MetresPerPixel = raw.MmPerPixel.HasValue
                    ? Math.Round(MeasurementUnitConverter.MmToMetres(raw.MmPerPixel.Value), 6, MidpointRounding.AwayFromZero)
                    : null,
                EstimatedLengthM = raw.EstimatedLengthMm.HasValue
                    ? Math.Round(MeasurementUnitConverter.MmToMetres(raw.EstimatedLengthMm.Value), 4, MidpointRounding.AwayFromZero)
                    : null,
                EstimatedWidthM = raw.EstimatedWidthMm.HasValue
                    ? Math.Round(MeasurementUnitConverter.MmToMetres(raw.EstimatedWidthMm.Value), 4, MidpointRounding.AwayFromZero)
                    : null,
                EstimatedHeightM = raw.EstimatedHeightMm.HasValue
                    ? Math.Round(MeasurementUnitConverter.MmToMetres(raw.EstimatedHeightMm.Value), 4, MidpointRounding.AwayFromZero)
                    : null,
                RequiresManualHeight = raw.RequiresManualHeight,
                ConfidenceScore = raw.ConfidenceScore,
                PerspectiveCorrected = raw.PerspectiveCorrected
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to reach Python AI inference service at {Url}", _options.InferenceServiceUrl);
            return null;
        }
    }

    private sealed class PythonEstimateResponse
    {
        public bool ModelAvailable { get; set; }
        public string? ModelUsed { get; set; }
        public string StatusMessage { get; set; } = string.Empty;
        public List<string> Warnings { get; set; } = new();
        public int ImageWidthPx { get; set; }
        public int ImageHeightPx { get; set; }
        public BoundingBoxDto? ParcelBox { get; set; }
        public BoundingBoxDto? ReferenceBox { get; set; }
        public List<BoundingBoxDto> Detections { get; set; } = new();
        public decimal? MmPerPixel { get; set; }
        public decimal? EstimatedLengthMm { get; set; }
        public decimal? EstimatedWidthMm { get; set; }
        public decimal? EstimatedHeightMm { get; set; }
        public bool RequiresManualHeight { get; set; } = true;
        public decimal? ConfidenceScore { get; set; }
        public bool PerspectiveCorrected { get; set; }
    }
}

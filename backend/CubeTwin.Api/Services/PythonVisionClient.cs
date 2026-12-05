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
                return (false, $"AI inference service returned {(int)response.StatusCode}.");

            return (true, "Pretrained AI inference service is online (Grounding DINO + Depth Anything V2 Metric + OpenCV).");
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Python vision service health check failed");
            return (false, $"AI inference service is not running at {_options.InferenceServiceUrl}. Start vision-service or enter measurements manually.");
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

            using var response = await _http.PostAsync("estimate", form, ct);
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

using System.Text.Json;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CubeTwin.Api.Services;

public interface IParcelRegistrationService
{
    Task<ConveyorVisionDashboardDto> GetDashboardAsync(CancellationToken ct = default);
    Task<List<ConveyorVisionParcelResponse>> GetAllAsync(string? search, RegistrationMethod? method, MeasurementStatus? status, CancellationToken ct = default);
    Task<ConveyorVisionParcelResponse?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<List<ParcelResponse>> GetLoadPlannerReadyParcelsAsync(CancellationToken ct = default);
    Task<ConveyorVisionParcelResponse> RegisterManualAsync(ManualParcelRegistrationRequest request, CancellationToken ct = default);
    Task<ConveyorVisionParcelResponse> CreateImageDraftAsync(
        Stream imageStream,
        string fileName,
        string? name,
        string? category,
        string? description,
        decimal? weightKg,
        bool fragile,
        CancellationToken ct = default);
    Task<ConveyorVisionParcelResponse?> ProcessImageAsync(Guid id, ProcessParcelImageRequest? request, CancellationToken ct = default);
    Task<ConveyorVisionParcelResponse?> UpdateMeasurementsAsync(Guid id, UpdateEstimatedDimensionsRequest request, CancellationToken ct = default);
    Task<ConveyorVisionParcelResponse?> VerifyMeasurementsAsync(Guid id, VerifyParcelMeasurementsRequest request, CancellationToken ct = default);
    Task<(Stream Stream, string ContentType)?> OpenImageAsync(Guid id, CancellationToken ct = default);
}

public class ParcelRegistrationService : IParcelRegistrationService
{
    private readonly CubeTwinDbContext _db;
    private readonly IImageStorageService _storage;
    private readonly IParcelDimensionService _dimensions;
    private readonly IParcelDetectionService _detection;
    private readonly IPythonVisionClient? _pythonVision;
    private readonly IControlTowerNotificationService? _notifications;
    private readonly IAlertService? _alerts;

    public ParcelRegistrationService(
        CubeTwinDbContext db,
        IImageStorageService storage,
        IParcelDimensionService dimensions,
        IParcelDetectionService detection,
        IPythonVisionClient? pythonVision = null,
        IControlTowerNotificationService? notifications = null,
        IAlertService? alerts = null)
    {
        _db = db;
        _storage = storage;
        _dimensions = dimensions;
        _detection = detection;
        _pythonVision = pythonVision;
        _notifications = notifications;
        _alerts = alerts;
    }

    public async Task<ConveyorVisionDashboardDto> GetDashboardAsync(CancellationToken ct = default)
    {
        var parcels = await _db.Parcels.AsNoTracking().ToListAsync(ct);
        var activePlacedSet = (await GetActivePlacedParcelIdsAsync(ct)).ToHashSet();

        var mapped = parcels.Select(MapToResponse).ToList();
        var (pythonAvailable, pythonMsg) = _pythonVision is not null
            ? await _pythonVision.CheckHealthAsync(ct)
            : (false, "Pretrained AI inference service is not configured.");

        var modelAvailable = pythonAvailable;
        var modelStatusMessage = pythonMsg;

        return new ConveyorVisionDashboardDto
        {
            TotalParcels = mapped.Count,
            ManualParcels = mapped.Count(p => p.RegistrationMethod == RegistrationMethod.MANUAL),
            ImageProcessedParcels = mapped.Count(p => p.AiDetected),
            PendingVerificationCount = mapped.Count(p => p.MeasurementStatus is MeasurementStatus.PENDING or MeasurementStatus.ESTIMATED),
            VerifiedParcels = mapped.Count(p => p.MeasurementStatus == MeasurementStatus.VERIFIED),
            LoadPlannerReadyCount = parcels.Count(p => _dimensions.IsReadyForLoadPlanner(p) && !activePlacedSet.Contains(p.Id)),
            ModelAvailable = modelAvailable,
            ModelStatusMessage = modelStatusMessage,
            RecentParcels = mapped
                .OrderByDescending(p => p.CreatedAtUtc)
                .Take(6)
                .ToList()
        };
    }

    public async Task<List<ConveyorVisionParcelResponse>> GetAllAsync(
        string? search,
        RegistrationMethod? method,
        MeasurementStatus? status,
        CancellationToken ct = default)
    {
        var query = _db.Parcels.AsNoTracking().AsQueryable();

        if (method.HasValue)
            query = query.Where(p => p.RegistrationMethod == method.Value);

        if (status.HasValue)
            query = query.Where(p => p.MeasurementStatus == status.Value);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(p =>
                p.TrackingNumber.ToLower().Contains(term) ||
                (p.Name != null && p.Name.ToLower().Contains(term)) ||
                (p.Category != null && p.Category.ToLower().Contains(term)) ||
                p.Destination.ToLower().Contains(term));
        }

        var items = await query
            .OrderByDescending(p => p.UpdatedAtUtc)
            .ToListAsync(ct);

        return items.Select(MapToResponse).ToList();
    }

    public async Task<ConveyorVisionParcelResponse?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var parcel = await _db.Parcels.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        return parcel is null ? null : MapToResponse(parcel);
    }

    public async Task<List<ParcelResponse>> GetLoadPlannerReadyParcelsAsync(CancellationToken ct = default)
    {
        var activePlacedParcelIds = await GetActivePlacedParcelIdsAsync(ct);

        var parcels = await _db.Parcels
            .AsNoTracking()
            .Where(p =>
                (p.MeasurementStatus == MeasurementStatus.MANUAL || p.MeasurementStatus == MeasurementStatus.VERIFIED) &&
                p.Status != ParcelStatus.Delivered &&
                p.Length > 0 && p.Width > 0 && p.Height > 0 && p.Weight > 0 &&
                !activePlacedParcelIds.Contains(p.Id))
            .OrderBy(p => p.DeliverySequence)
            .ToListAsync(ct);

        return parcels.Select(EntityMapper.ToResponse).ToList();
    }

    private Task<List<Guid>> GetActivePlacedParcelIdsAsync(CancellationToken ct) =>
        _db.LoadingPlanItems
            .AsNoTracking()
            .Where(i => i.IsPlaced &&
                (i.LoadingPlan!.Status == LoadingPlanStatus.Confirmed ||
                 i.LoadingPlan.Status == LoadingPlanStatus.Dispatched))
            .Select(i => i.ParcelId)
            .Distinct()
            .ToListAsync(ct);

    public async Task<ConveyorVisionParcelResponse> RegisterManualAsync(
        ManualParcelRegistrationRequest request,
        CancellationToken ct = default)
    {
        var trackingNumber = string.IsNullOrWhiteSpace(request.TrackingNumber)
            ? await GenerateTrackingNumberAsync(ct)
            : request.TrackingNumber.Trim();

        var lowerTrackingNumber = trackingNumber.ToLower();
        if (await _db.Parcels.AnyAsync(p => p.TrackingNumber.ToLower() == lowerTrackingNumber, ct))
        {
            throw new ParcelRegistrationConflictException(
                "Duplicate tracking number",
                $"A parcel with tracking number '{trackingNumber}' already exists.");
        }

        var nextSequence = await GetNextDeliverySequenceAsync(ct);
        var now = DateTime.UtcNow;

        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = trackingNumber,
            Name = request.Name.Trim(),
            Category = request.Category.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            Destination = string.IsNullOrWhiteSpace(request.Destination) ? "Hub Intake" : request.Destination.Trim(),
            Length = request.LengthM,
            Width = request.WidthM,
            Height = request.HeightM,
            Weight = request.WeightKg,
            DeliverySequence = nextSequence,
            Fragile = request.Fragile,
            Status = ParcelStatus.Received,
            RegistrationMethod = RegistrationMethod.MANUAL,
            MeasurementStatus = MeasurementStatus.MANUAL,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        _dimensions.UpdateCalculatedVolume(parcel);
        _db.Parcels.Add(parcel);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            if (await _db.Parcels.AnyAsync(p => p.TrackingNumber.ToLower() == lowerTrackingNumber, ct))
            {
                throw new ParcelRegistrationConflictException(
                    "Duplicate tracking number",
                    $"A parcel with tracking number '{trackingNumber}' already exists.");
            }
            throw;
        }

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "ParcelCreated",
                "Parcel",
                parcel.Id,
                $"Manual parcel {parcel.TrackingNumber} registered.",
                DateTime.UtcNow), ct);
        }

        return MapToResponse(parcel);
    }

    public async Task<ConveyorVisionParcelResponse> CreateImageDraftAsync(
        Stream imageStream,
        string fileName,
        string? name,
        string? category,
        string? description,
        decimal? weightKg,
        bool fragile,
        CancellationToken ct = default)
    {
        var imageRef = await _storage.SaveImageAsync(imageStream, fileName, ct);
        var now = DateTime.UtcNow;

        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = await GenerateTrackingNumberAsync(ct),
            Name = string.IsNullOrWhiteSpace(name) ? "Unverified Image Parcel" : name.Trim(),
            Category = string.IsNullOrWhiteSpace(category) ? "Standard Box" : category.Trim(),
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            Destination = "Hub Intake",
            Length = 0m,
            Width = 0m,
            Height = 0m,
            Weight = weightKg is > 0 ? weightKg.Value : 0m,
            DeliverySequence = await GetNextDeliverySequenceAsync(ct),
            Fragile = fragile,
            Status = ParcelStatus.Received,
            RegistrationMethod = RegistrationMethod.IMAGE,
            MeasurementStatus = MeasurementStatus.PENDING,
            ImageReference = imageRef,
            VolumeCm3 = 0m,
            VolumeM3 = 0m,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        _db.Parcels.Add(parcel);
        await _db.SaveChangesAsync(ct);

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "ParcelCreated",
                "Parcel",
                parcel.Id,
                $"Image draft parcel {parcel.TrackingNumber} created.",
                DateTime.UtcNow), ct);
        }

        return MapToResponse(parcel);
    }

    public async Task<ConveyorVisionParcelResponse?> ProcessImageAsync(
        Guid id,
        ProcessParcelImageRequest? request,
        CancellationToken ct = default)
    {
        var parcel = await _db.Parcels.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (parcel is null) return null;

        if (string.IsNullOrWhiteSpace(parcel.ImageReference))
            throw new InvalidOperationException("This parcel has no uploaded image to process.");

        await using var stream = await _storage.OpenReadAsync(parcel.ImageReference, ct);
        if (stream is null)
            throw new InvalidOperationException("Uploaded image file could not be found in storage.");

        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, ct);
        var result = await _detection.AnalyzeImageAsync(ms.ToArray(), parcel.ImageReference, request, ct);

        if (result.EstimatedLengthM is > 0)
            parcel.Length = result.EstimatedLengthM.Value;
        if (result.EstimatedWidthM is > 0)
            parcel.Width = result.EstimatedWidthM.Value;
        if (result.EstimatedHeightM is > 0)
            parcel.Height = result.EstimatedHeightM.Value;

        parcel.ConfidenceScore = result.ConfidenceScore;
        parcel.DetectionMetadataJson = JsonSerializer.Serialize(result);

        var wasAlreadyVerified = parcel.MeasurementStatus == MeasurementStatus.VERIFIED;
        var hasEstimatedDimensions = result.ModelAvailable
            && (result.EstimatedLengthM is > 0 || result.EstimatedWidthM is > 0);

        if (hasEstimatedDimensions && !wasAlreadyVerified)
            parcel.MeasurementStatus = MeasurementStatus.ESTIMATED;

        _dimensions.UpdateCalculatedVolume(parcel);
        parcel.UpdatedAtUtc = DateTime.UtcNow;

        await using var tx = _alerts is not null && _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(ct)
            : null;

        try
        {
            await _db.SaveChangesAsync(ct);

            if (_alerts is not null && !wasAlreadyVerified)
            {
                if (!hasEstimatedDimensions)
                {
                    var reason = string.IsNullOrWhiteSpace(result.StatusMessage)
                        ? $"Automatic dimension detection failed for parcel '{parcel.TrackingNumber}'."
                        : result.StatusMessage;
                    await _alerts.RaiseParcelDimensionDetectionFailedAsync(
                        parcel.Id,
                        parcel.TrackingNumber,
                        reason,
                        ct);
                }
                else if (result.RequiresManualHeight
                         || result.EstimatedHeightM is not > 0
                         || parcel.MeasurementStatus == MeasurementStatus.ESTIMATED)
                {
                    var reason = result.RequiresManualHeight || result.EstimatedHeightM is not > 0
                        ? $"Estimated dimensions for parcel '{parcel.TrackingNumber}' require manual height entry and verification."
                        : $"Estimated dimensions for parcel '{parcel.TrackingNumber}' require manual verification before load planning.";
                    await _alerts.RaiseParcelDimensionVerificationRequiredAsync(
                        parcel.Id,
                        parcel.TrackingNumber,
                        reason,
                        ct);
                }
            }

            if (tx is not null)
                await tx.CommitAsync(ct);
        }
        catch
        {
            if (tx is not null)
                await tx.RollbackAsync(ct);
            throw;
        }

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "ParcelMeasurementsEstimated",
                "Parcel",
                parcel.Id,
                $"Image processed for parcel {parcel.TrackingNumber}.",
                DateTime.UtcNow), ct);
        }

        return MapToResponse(parcel);
    }

    public async Task<ConveyorVisionParcelResponse?> UpdateMeasurementsAsync(
        Guid id,
        UpdateEstimatedDimensionsRequest request,
        CancellationToken ct = default)
    {
        var parcel = await _db.Parcels.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (parcel is null) return null;

        await ValidateTruckWeightCapacityAsync(parcel, request.WeightKg, ct);

        var weightChanged = parcel.Weight != request.WeightKg;
        ApplyEditableFields(parcel, request);
        if (parcel.MeasurementStatus == MeasurementStatus.PENDING)
            parcel.MeasurementStatus = MeasurementStatus.ESTIMATED;

        _dimensions.UpdateCalculatedVolume(parcel);
        parcel.UpdatedAtUtc = DateTime.UtcNow;

        var needsCapacitySync = _alerts is not null &&
                                weightChanged &&
                                !string.IsNullOrWhiteSpace(parcel.TruckId) &&
                                parcel.Status != ParcelStatus.Delivered;

        await using var tx = needsCapacitySync && _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(ct)
            : null;

        try
        {
            await _db.SaveChangesAsync(ct);

            if (needsCapacitySync)
            {
                await _alerts!.SyncTruckCapacityAlertAsync(parcel.TruckId!, ct);
            }

            if (tx is not null)
                await tx.CommitAsync(ct);
        }
        catch
        {
            if (tx is not null)
                await tx.RollbackAsync(ct);
            throw;
        }

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "ParcelMeasurementsUpdated",
                "Parcel",
                parcel.Id,
                $"Estimated measurements updated for parcel {parcel.TrackingNumber}.",
                DateTime.UtcNow), ct);
        }

        return MapToResponse(parcel);
    }

    public async Task<ConveyorVisionParcelResponse?> VerifyMeasurementsAsync(
        Guid id,
        VerifyParcelMeasurementsRequest request,
        CancellationToken ct = default)
    {
        if (!request.ConfirmVerification)
            throw new InvalidOperationException("Explicit confirmation is required to verify measurements.");

        var parcel = await _db.Parcels.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (parcel is null) return null;

        await ValidateTruckWeightCapacityAsync(parcel, request.WeightKg, ct);

        ApplyEditableFields(parcel, request);
        parcel.MeasurementStatus = MeasurementStatus.VERIFIED;
        _dimensions.UpdateCalculatedVolume(parcel);
        parcel.UpdatedAtUtc = DateTime.UtcNow;

        await using var tx = _alerts is not null && _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(ct)
            : null;

        try
        {
            await _db.SaveChangesAsync(ct);

            if (_alerts is not null)
            {
                var resolutionNotes = $"Measurements verified for parcel '{parcel.TrackingNumber}' ({parcel.Length:0.####} x {parcel.Width:0.####} x {parcel.Height:0.####} m, {parcel.Weight:0.##} kg).";
                await _alerts.ResolveActiveAlertByDedupeKeyAsync(
                    $"ParcelDimensionVerificationRequired:{parcel.Id:D}",
                    resolutionNotes,
                    ct);
                await _alerts.ResolveActiveAlertByDedupeKeyAsync(
                    $"ParcelDimensionDetectionFailed:{parcel.Id:D}",
                    resolutionNotes,
                    ct);

                if (!string.IsNullOrWhiteSpace(parcel.TruckId) && parcel.Status != ParcelStatus.Delivered)
                {
                    await _alerts.SyncTruckCapacityAlertAsync(parcel.TruckId, ct);
                }
            }

            if (tx is not null)
                await tx.CommitAsync(ct);
        }
        catch
        {
            if (tx is not null)
                await tx.RollbackAsync(ct);
            throw;
        }

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "ParcelMeasurementsVerified",
                "Parcel",
                parcel.Id,
                $"Measurements verified for parcel {parcel.TrackingNumber}.",
                DateTime.UtcNow), ct);
        }

        return MapToResponse(parcel);
    }

    public async Task<(Stream Stream, string ContentType)?> OpenImageAsync(Guid id, CancellationToken ct = default)
    {
        var parcel = await _db.Parcels.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (parcel is null || string.IsNullOrWhiteSpace(parcel.ImageReference))
            return null;

        var stream = await _storage.OpenReadAsync(parcel.ImageReference, ct);
        if (stream is null) return null;

        return (stream, _storage.GetContentType(parcel.ImageReference));
    }

    private void ApplyEditableFields(Parcel parcel, UpdateEstimatedDimensionsRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.Name))
            parcel.Name = request.Name.Trim();
        if (!string.IsNullOrWhiteSpace(request.Category))
            parcel.Category = request.Category.Trim();
        if (request.Description is not null)
            parcel.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();

        parcel.Fragile = request.Fragile;
        parcel.Length = request.LengthM;
        parcel.Width = request.WidthM;
        parcel.Height = request.HeightM;
        parcel.Weight = request.WeightKg;
    }

    private async Task<string> GenerateTrackingNumberAsync(CancellationToken ct)
    {
        var prefix = $"CV-{DateTime.UtcNow:yyyyMMdd}";
        for (var i = 0; i < 10; i++)
        {
            var candidate = $"{prefix}-{Random.Shared.Next(1000, 9999)}";
            var exists = await _db.Parcels.AnyAsync(p => p.TrackingNumber == candidate, ct);
            if (!exists) return candidate;
        }
        return $"CV-{Guid.NewGuid():N}"[..18].ToUpperInvariant();
    }

    private async Task<int> GetNextDeliverySequenceAsync(CancellationToken ct)
    {
        var max = await _db.Parcels.Select(p => (int?)p.DeliverySequence).MaxAsync(ct);
        return (max ?? 0) + 1;
    }

    private ConveyorVisionParcelResponse MapToResponse(Parcel parcel)
    {
        var detection = DeserializeDetection(parcel.DetectionMetadataJson);
        var aiDetected = parcel.RegistrationMethod == RegistrationMethod.IMAGE
            && detection is { ModelAvailable: true }
            && (detection.ParcelBox is not null
                || detection.EstimatedLengthM is > 0
                || detection.EstimatedWidthM is > 0
                || parcel.ConfidenceScore is > 0);

        return new ConveyorVisionParcelResponse
        {
            Id = parcel.Id,
            TrackingNumber = parcel.TrackingNumber,
            Name = parcel.Name ?? parcel.TrackingNumber,
            Category = parcel.Category ?? "Standard",
            Description = parcel.Description,
            Destination = parcel.Destination,
            LengthM = parcel.Length,
            WidthM = parcel.Width,
            HeightM = parcel.Height,
            WeightKg = parcel.Weight,
            VolumeCm3 = parcel.VolumeCm3,
            VolumeM3 = parcel.VolumeM3,
            Fragile = parcel.Fragile,
            Status = parcel.Status,
            RegistrationMethod = parcel.RegistrationMethod,
            MeasurementStatus = parcel.MeasurementStatus,
            AiDetected = aiDetected,
            ImageReference = parcel.ImageReference,
            SecondaryImageReference = parcel.SecondaryImageReference,
            ConfidenceScore = parcel.ConfidenceScore,
            DetectionResult = detection,
            ReadyForLoadPlanner = _dimensions.IsReadyForLoadPlanner(parcel),
            CreatedAtUtc = parcel.CreatedAtUtc,
            UpdatedAtUtc = parcel.UpdatedAtUtc
        };
    }

    private async Task ValidateTruckWeightCapacityAsync(Parcel parcel, decimal newWeightKg, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(parcel.TruckId) || parcel.Status == ParcelStatus.Delivered)
            return;

        var normalizedCode = parcel.TruckId.Trim().ToUpperInvariant();
        var truck = await _db.Trucks.AsNoTracking()
            .FirstOrDefaultAsync(t => t.TruckCode == normalizedCode, ct);
        if (truck is null)
            return;

        var otherActiveWeight = await _db.Parcels
            .AsNoTracking()
            .Where(p => p.TruckId == truck.TruckCode && p.Id != parcel.Id && p.Status != ParcelStatus.Delivered)
            .SumAsync(p => p.Weight, ct);

        if (otherActiveWeight + newWeightKg > truck.MaxWeightCapacity)
        {
            var remaining = Math.Max(0m, truck.MaxWeightCapacity - otherActiveWeight);
            throw new ParcelRegistrationConflictException(
                "Truck capacity exceeded",
                $"Truck '{truck.TruckCode}' has {remaining} kg of capacity left " +
                $"(max {truck.MaxWeightCapacity} kg), but this parcel weighs {newWeightKg} kg.");
        }
    }

    private static DetectionResultDto? DeserializeDetection(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            return JsonSerializer.Deserialize<DetectionResultDto>(json);
        }
        catch
        {
            return null;
        }
    }
}

public sealed class ParcelRegistrationConflictException : Exception
{
    public string Title { get; }

    public ParcelRegistrationConflictException(string title, string message) : base(message)
    {
        Title = title;
    }
}

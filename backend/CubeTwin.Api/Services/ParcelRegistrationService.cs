using System.Text.Json;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CubeTwin.Api.Services;

public interface IParcelRegistrationService
{
    Task<ConveyorVisionDashboardDto> GetDashboardAsync(CancellationToken ct = default);
    Task<List<ConveyorVisionParcelResponse>> GetAllAsync(
        string? search,
        RegistrationMethod? method,
        MeasurementStatus? status,
        bool excludeVerified = false,
        CancellationToken ct = default);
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

        var mapped = await MapToResponsesAsync(parcels, ct);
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
        bool excludeVerified = false,
        CancellationToken ct = default)
    {
        var query = _db.Parcels.AsNoTracking().AsQueryable();

        if (method.HasValue)
            query = query.Where(p => p.RegistrationMethod == method.Value);

        if (status.HasValue)
            query = query.Where(p => p.MeasurementStatus == status.Value);

        if (excludeVerified)
            query = query.Where(p => p.MeasurementStatus != MeasurementStatus.VERIFIED);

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

        return await MapToResponsesAsync(items, ct);
    }

    public async Task<ConveyorVisionParcelResponse?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var parcel = await _db.Parcels.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        return parcel is null ? null : await MapToResponseAsync(parcel, ct);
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

        var routeLinks = await LoadRouteLinksAsync(parcels.Select(p => p.Id).ToList(), ct);
        return parcels.Select(p =>
        {
            var resp = EntityMapper.ToResponse(p);
            if (routeLinks.TryGetValue(p.Id, out var link))
            {
                resp.RouteId = link.RouteId;
                resp.RouteCode = link.RouteCode;
                resp.RouteName = link.RouteName;
                resp.RouteStopId = link.RouteStopId;
                resp.RouteStopSequence = link.RouteStopSequence;
                resp.RouteStopName = link.RouteStopName;
            }
            return resp;
        }).ToList();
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
        var isAutoGenerated = string.IsNullOrWhiteSpace(request.TrackingNumber);
        var explicitTrackingNumber = isAutoGenerated ? null : request.TrackingNumber!.Trim();

        if (!isAutoGenerated)
        {
            var lowerExplicit = explicitTrackingNumber!.ToLowerInvariant();
            if (await _db.Parcels.AnyAsync(p => p.TrackingNumber.Trim().ToLower() == lowerExplicit, ct))
            {
                throw new ParcelRegistrationConflictException(
                    "Duplicate tracking number",
                    $"A parcel with tracking number '{explicitTrackingNumber}' already exists.");
            }
        }

        const int maxGeneratedAttempts = 5;
        var maxAttempts = isAutoGenerated ? maxGeneratedAttempts : 1;
        var now = DateTime.UtcNow;
        Parcel? savedParcel = null;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var trackingNumber = isAutoGenerated
                ? await GenerateTrackingNumberAsync(ct)
                : explicitTrackingNumber!;
            var lowerTrackingNumber = trackingNumber.ToLowerInvariant();
            var nextSequence = await GetNextDeliverySequenceAsync(ct);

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

            await using var tx = _db.Database.IsRelational()
                ? await _db.Database.BeginTransactionAsync(ct)
                : null;

            try
            {
                await ApplyTruckAndRouteAsync(
                    parcel,
                    request.TruckId,
                    request.RouteId,
                    request.RouteStopId,
                    syncRouteAssignment: request.RouteId.HasValue || request.RouteStopId.HasValue || request.TruckId.HasValue,
                    newWeightKg: request.WeightKg,
                    isCreate: true,
                    ct);

                _db.Parcels.Add(parcel);
                await _db.SaveChangesAsync(ct);

                if (_alerts is not null && !string.IsNullOrWhiteSpace(parcel.TruckId))
                {
                    await _alerts.SyncTruckCapacityAlertAsync(parcel.TruckId, ct);
                }

                if (tx is not null)
                    await tx.CommitAsync(ct);

                savedParcel = parcel;
                break;
            }
            catch (DbUpdateException ex)
            {
                if (tx is not null)
                    await tx.RollbackAsync(ct);

                DetachFailedParcelAttempt(parcel);

                var isTrackingViolation = IsTrackingNumberUniqueViolation(ex);
                if (isAutoGenerated)
                {
                    if (!isTrackingViolation)
                        throw;

                    if (attempt == maxAttempts)
                    {
                        throw new ParcelRegistrationConflictException(
                            "Duplicate tracking number",
                            "Could not generate a unique tracking number after multiple attempts. Please retry.");
                    }

                    continue;
                }

                if (isTrackingViolation ||
                    await _db.Parcels.AnyAsync(p => p.TrackingNumber.Trim().ToLower() == lowerTrackingNumber, ct))
                {
                    throw new ParcelRegistrationConflictException(
                        "Duplicate tracking number",
                        $"A parcel with tracking number '{trackingNumber}' already exists.");
                }

                throw;
            }
            catch
            {
                if (tx is not null)
                    await tx.RollbackAsync(ct);
                DetachFailedParcelAttempt(parcel);
                throw;
            }
        }

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "ParcelCreated",
                "Parcel",
                savedParcel!.Id,
                $"Manual parcel {savedParcel.TrackingNumber} registered.",
                DateTime.UtcNow), ct);
        }

        return await MapToResponseAsync(savedParcel!, ct);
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

        const int maxAttempts = 5;
        Parcel? parcel = null;
        try
        {
            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                var generatedTrackingNumber = await GenerateTrackingNumberAsync(ct);
                var candidate = new Parcel
                {
                    Id = Guid.NewGuid(),
                    TrackingNumber = generatedTrackingNumber,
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

                _db.Parcels.Add(candidate);
                try
                {
                    await _db.SaveChangesAsync(ct);
                    parcel = candidate;
                    break;
                }
                catch (DbUpdateException ex)
                {
                    _db.Entry(candidate).State = EntityState.Detached;
                    var normalized = generatedTrackingNumber.Trim().ToLowerInvariant();
                    var isCollision = IsTrackingNumberUniqueViolation(ex) ||
                        await _db.Parcels.AnyAsync(p => p.TrackingNumber.Trim().ToLower() == normalized, ct);

                    if (!isCollision)
                        throw;

                    if (attempt == maxAttempts)
                    {
                        throw new ParcelRegistrationConflictException(
                            "Duplicate tracking number",
                            "Could not generate a unique tracking number after multiple attempts. Please retry.");
                    }
                }
            }
        }
        catch
        {
            // Clean up only the image saved by this request if draft persistence failed.
            await TryDeleteUploadedImageAsync(imageRef);
            throw;
        }

        if (_notifications is not null)
        {
            await _notifications.PublishAsync(new ControlTowerUpdateEvent(
                "ParcelCreated",
                "Parcel",
                parcel!.Id,
                $"Image draft parcel {parcel.TrackingNumber} created.",
                DateTime.UtcNow), ct);
        }

        return await MapToResponseAsync(parcel!, ct);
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

        return await MapToResponseAsync(parcel, ct);
    }

    public async Task<ConveyorVisionParcelResponse?> UpdateMeasurementsAsync(
        Guid id,
        UpdateEstimatedDimensionsRequest request,
        CancellationToken ct = default)
    {
        var parcel = await _db.Parcels.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (parcel is null) return null;

        var previousTruckCode = parcel.TruckId;
        var weightChanged = parcel.Weight != request.WeightKg;
        var managingRouteInline = request.SyncRouteAssignment || request.RouteId.HasValue || request.RouteStopId.HasValue || request.TruckId.HasValue;

        await using var tx = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(ct)
            : null;

        try
        {
            var physicalOrPackingChanged =
                parcel.Length != request.LengthM ||
                parcel.Width != request.WidthM ||
                parcel.Height != request.HeightM ||
                parcel.Weight != request.WeightKg ||
                parcel.Fragile != request.Fragile;

            if (physicalOrPackingChanged)
            {
                await EnsureNotLockedInConfirmedLoadPlanAsync(
                    parcel,
                    "cannot change its dimensions, weight, or fragility",
                    ct);
            }

            if (managingRouteInline)
            {
                await ApplyTruckAndRouteAsync(
                    parcel,
                    request.TruckId,
                    request.RouteId,
                    request.RouteStopId,
                    request.SyncRouteAssignment,
                    request.WeightKg,
                    isCreate: false,
                    ct);
            }
            else
            {
                await ValidateTruckWeightCapacityAsync(parcel, request.WeightKg, ct);
            }

            ApplyEditableFields(parcel, request);
            if (parcel.MeasurementStatus == MeasurementStatus.PENDING)
                parcel.MeasurementStatus = MeasurementStatus.ESTIMATED;

            _dimensions.UpdateCalculatedVolume(parcel);
            parcel.UpdatedAtUtc = DateTime.UtcNow;

            await _db.SaveChangesAsync(ct);

            if (_alerts is not null && (weightChanged || !string.Equals(previousTruckCode, parcel.TruckId, StringComparison.OrdinalIgnoreCase)))
            {
                if (!string.IsNullOrWhiteSpace(previousTruckCode) &&
                    !string.Equals(previousTruckCode, parcel.TruckId, StringComparison.OrdinalIgnoreCase))
                {
                    await _alerts.SyncTruckCapacityAlertAsync(previousTruckCode, ct);
                }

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
                "ParcelMeasurementsUpdated",
                "Parcel",
                parcel.Id,
                $"Estimated measurements updated for parcel {parcel.TrackingNumber}.",
                DateTime.UtcNow), ct);
        }

        return await MapToResponseAsync(parcel, ct);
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

        var previousTruckCode = parcel.TruckId;
        var managingRouteInline = request.SyncRouteAssignment || request.RouteId.HasValue || request.RouteStopId.HasValue || request.TruckId.HasValue;

        await using var tx = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(ct)
            : null;

        try
        {
            var physicalOrPackingChanged =
                parcel.Length != request.LengthM ||
                parcel.Width != request.WidthM ||
                parcel.Height != request.HeightM ||
                parcel.Weight != request.WeightKg ||
                parcel.Fragile != request.Fragile;

            if (physicalOrPackingChanged)
            {
                await EnsureNotLockedInConfirmedLoadPlanAsync(
                    parcel,
                    "cannot change its dimensions, weight, or fragility",
                    ct);
            }

            if (managingRouteInline)
            {
                await ApplyTruckAndRouteAsync(
                    parcel,
                    request.TruckId,
                    request.RouteId,
                    request.RouteStopId,
                    request.SyncRouteAssignment,
                    request.WeightKg,
                    isCreate: false,
                    ct);
            }
            else
            {
                await ValidateTruckWeightCapacityAsync(parcel, request.WeightKg, ct);
            }

            ApplyEditableFields(parcel, request);
            parcel.MeasurementStatus = MeasurementStatus.VERIFIED;
            _dimensions.UpdateCalculatedVolume(parcel);
            parcel.UpdatedAtUtc = DateTime.UtcNow;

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

                if (!string.IsNullOrWhiteSpace(previousTruckCode) &&
                    !string.Equals(previousTruckCode, parcel.TruckId, StringComparison.OrdinalIgnoreCase))
                {
                    await _alerts.SyncTruckCapacityAlertAsync(previousTruckCode, ct);
                }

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

        return await MapToResponseAsync(parcel, ct);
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

    protected virtual async Task<string> GenerateTrackingNumberAsync(CancellationToken ct)
    {
        var prefix = $"CV-{DateTime.UtcNow:yyyyMMdd}";
        for (var i = 0; i < 10; i++)
        {
            var candidate = $"{prefix}-{Random.Shared.Next(1000, 9999)}";
            var normalized = candidate.Trim().ToLowerInvariant();
            var exists = await _db.Parcels.AnyAsync(p => p.TrackingNumber.Trim().ToLower() == normalized, ct);
            if (!exists) return candidate;
        }
        return $"CV-{Guid.NewGuid():N}"[..18].ToUpperInvariant();
    }

    private void DetachFailedParcelAttempt(Parcel parcel)
    {
        var parcelEntry = _db.Entry(parcel);
        if (parcelEntry.State != EntityState.Detached)
            parcelEntry.State = EntityState.Detached;

        foreach (var stopEntry in _db.ChangeTracker
                     .Entries<RouteStopParcel>()
                     .Where(e => e.Entity.ParcelId == parcel.Id && e.State == EntityState.Added)
                     .ToList())
        {
            stopEntry.State = EntityState.Detached;
        }
    }

    private async Task TryDeleteUploadedImageAsync(string imageRef)
    {
        if (string.IsNullOrWhiteSpace(imageRef))
            return;

        try
        {
            await _storage.DeleteAsync(imageRef, CancellationToken.None);
        }
        catch
        {
            // Never mask the original persistence exception if cleanup fails.
        }
    }

    private static bool IsTrackingNumberUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg &&
        (string.Equals(pg.ConstraintName, "IX_parcels_TrackingNumber", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(pg.ConstraintName, "UX_parcels_TrackingNumber_Normalized", StringComparison.OrdinalIgnoreCase));

    private async Task<int> GetNextDeliverySequenceAsync(CancellationToken ct)
    {
        var max = await _db.Parcels.Select(p => (int?)p.DeliverySequence).MaxAsync(ct);
        return (max ?? 0) + 1;
    }

    private sealed record RouteLinkInfo(
        Guid RouteId,
        string RouteCode,
        string RouteName,
        Guid RouteStopId,
        int RouteStopSequence,
        string RouteStopName);

    private async Task<Dictionary<Guid, RouteLinkInfo>> LoadRouteLinksAsync(
        IReadOnlyCollection<Guid> parcelIds,
        CancellationToken ct)
    {
        if (parcelIds.Count == 0)
            return new Dictionary<Guid, RouteLinkInfo>();

        var rows = await _db.RouteStopParcels
            .AsNoTracking()
            .Where(sp => parcelIds.Contains(sp.ParcelId))
            .Select(sp => new
            {
                sp.ParcelId,
                sp.AssignedAt,
                RouteId = sp.RouteStop.Route.Id,
                RouteCode = sp.RouteStop.Route.RouteCode,
                RouteName = sp.RouteStop.Route.RouteName,
                RouteStatus = sp.RouteStop.Route.Status,
                StopId = sp.RouteStopId,
                StopSeq = sp.RouteStop.SequenceNumber,
                StopName = sp.RouteStop.StopName
            })
            .ToListAsync(ct);

        return rows
            .GroupBy(x => x.ParcelId)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var best = g
                        .OrderByDescending(x => x.RouteStatus == RouteStatus.Planned || x.RouteStatus == RouteStatus.InProgress)
                        .ThenByDescending(x => x.AssignedAt)
                        .First();
                    return new RouteLinkInfo(
                        best.RouteId,
                        best.RouteCode,
                        best.RouteName,
                        best.StopId,
                        best.StopSeq,
                        best.StopName);
                });
    }

    private async Task<Dictionary<string, Guid>> LoadTruckEntityIdsAsync(
        IEnumerable<string?> truckCodes,
        CancellationToken ct)
    {
        var normalized = truckCodes
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (normalized.Count == 0)
            return new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);

        var trucks = await _db.Trucks
            .AsNoTracking()
            .Where(t => normalized.Contains(t.TruckCode))
            .Select(t => new { t.TruckCode, t.Id })
            .ToListAsync(ct);

        return trucks.ToDictionary(t => t.TruckCode, t => t.Id, StringComparer.OrdinalIgnoreCase);
    }

    private async Task<ConveyorVisionParcelResponse> MapToResponseAsync(Parcel parcel, CancellationToken ct)
    {
        var links = await LoadRouteLinksAsync([parcel.Id], ct);
        var truckIds = await LoadTruckEntityIdsAsync([parcel.TruckId], ct);
        links.TryGetValue(parcel.Id, out var routeLink);
        Guid? truckEntityId = !string.IsNullOrWhiteSpace(parcel.TruckId) &&
            truckIds.TryGetValue(parcel.TruckId.Trim(), out var tid)
            ? tid
            : null;
        return MapToResponse(parcel, truckEntityId, routeLink);
    }

    private async Task<List<ConveyorVisionParcelResponse>> MapToResponsesAsync(
        IReadOnlyCollection<Parcel> parcels,
        CancellationToken ct)
    {
        var links = await LoadRouteLinksAsync(parcels.Select(p => p.Id).ToList(), ct);
        var truckIds = await LoadTruckEntityIdsAsync(parcels.Select(p => p.TruckId), ct);

        return parcels.Select(p =>
        {
            links.TryGetValue(p.Id, out var routeLink);
            Guid? truckEntityId = !string.IsNullOrWhiteSpace(p.TruckId) &&
                truckIds.TryGetValue(p.TruckId.Trim(), out var tid)
                ? tid
                : null;
            return MapToResponse(p, truckEntityId, routeLink);
        }).ToList();
    }

    private ConveyorVisionParcelResponse MapToResponse(
        Parcel parcel,
        Guid? truckEntityId = null,
        RouteLinkInfo? routeLink = null)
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
            TruckId = truckEntityId,
            DeliverySequence = parcel.DeliverySequence,
            RouteId = routeLink?.RouteId,
            RouteCode = routeLink?.RouteCode,
            RouteName = routeLink?.RouteName,
            RouteStopId = routeLink?.RouteStopId,
            RouteStopSequence = routeLink?.RouteStopSequence,
            RouteStopName = routeLink?.RouteStopName,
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

    private async Task ApplyTruckAndRouteAsync(
        Parcel parcel,
        Guid? requestedTruckId,
        Guid? requestedRouteId,
        Guid? requestedRouteStopId,
        bool syncRouteAssignment,
        decimal newWeightKg,
        bool isCreate,
        CancellationToken ct)
    {
        if (requestedRouteId.HasValue ^ requestedRouteStopId.HasValue)
        {
            throw new InvalidOperationException("Both RouteId and RouteStopId must be provided together.");
        }

        Truck? requestedTruck = null;
        if (requestedTruckId.HasValue)
        {
            requestedTruck = await _db.Trucks.FirstOrDefaultAsync(t => t.Id == requestedTruckId.Value, ct);
            if (requestedTruck is null)
                throw new InvalidOperationException($"Truck '{requestedTruckId.Value}' does not exist.");
        }

        CubeTwin.Api.Models.Route? route = null;
        RouteStop? stop = null;
        if (requestedRouteId.HasValue && requestedRouteStopId.HasValue)
        {
            route = await _db.Routes
                .Include(r => r.Truck)
                .FirstOrDefaultAsync(r => r.Id == requestedRouteId.Value, ct);
            if (route is null)
                throw new InvalidOperationException($"Route '{requestedRouteId.Value}' does not exist.");

            stop = await _db.RouteStops
                .FirstOrDefaultAsync(s => s.Id == requestedRouteStopId.Value && s.RouteId == route.Id, ct);
            if (stop is null)
                throw new InvalidOperationException($"Route stop '{requestedRouteStopId.Value}' does not exist on route '{route.RouteCode}'.");
        }

        var targetTruck = requestedTruck ?? route?.Truck;

        if (_db.Database.IsRelational())
        {
            var lockCodes = new[] { parcel.TruckId?.Trim().ToUpperInvariant(), targetTruck?.TruckCode.Trim().ToUpperInvariant() }
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(c => c, StringComparer.Ordinal);

            foreach (var lockCode in lockCodes)
            {
                await _db.Database.ExecuteSqlRawAsync(
                    "SELECT 1 FROM trucks WHERE \"TruckCode\" = {0} FOR UPDATE",
                    new object[] { lockCode! },
                    ct);
            }
        }

        var shouldSyncRoute = syncRouteAssignment || requestedRouteId.HasValue || requestedRouteStopId.HasValue;
        var existingActiveAssignments = isCreate
            ? []
            : await _db.RouteStopParcels
                .Include(sp => sp.RouteStop)
                .ThenInclude(s => s.Route)
                .Where(sp =>
                    sp.ParcelId == parcel.Id &&
                    (sp.RouteStop.Route.Status == RouteStatus.Planned ||
                     sp.RouteStop.Route.Status == RouteStatus.InProgress) &&
                    (sp.RouteStop.Status == RouteStopStatus.Pending ||
                     sp.RouteStop.Status == RouteStopStatus.Arrived))
                .ToListAsync(ct);

        if (parcel.Status == ParcelStatus.Delivered && (shouldSyncRoute || targetTruck is not null))
        {
            throw new ParcelRegistrationConflictException(
                "Parcel already delivered",
                $"Parcel '{parcel.TrackingNumber}' is Delivered and cannot be assigned to a truck or route stop.");
        }

        if (route is not null && stop is not null)
        {
            if (route.Status is not (RouteStatus.Planned or RouteStatus.InProgress))
            {
                throw new ParcelRegistrationConflictException(
                    "Route is closed",
                    $"Cannot assign parcels to route '{route.RouteCode}' because its status is {route.Status}.");
            }

            if (stop.Status is RouteStopStatus.Completed or RouteStopStatus.Skipped)
            {
                throw new ParcelRegistrationConflictException(
                    "Stop is closed",
                    $"Cannot assign parcels to stop '{stop.StopName}' because its status is {stop.Status}.");
            }

            if (requestedTruck is not null &&
                !string.Equals(requestedTruck.TruckCode, route.Truck.TruckCode, StringComparison.OrdinalIgnoreCase))
            {
                throw new ParcelRegistrationConflictException(
                    "Route truck mismatch",
                    $"Route '{route.RouteCode}' belongs to truck '{route.Truck.TruckCode}', which does not match '{requestedTruck.TruckCode}'.");
            }
        }

        if (targetTruck is not null)
        {
            var truckChanged = !string.Equals(parcel.TruckId, targetTruck.TruckCode, StringComparison.OrdinalIgnoreCase);
            if (truckChanged && targetTruck.Status == TruckStatus.Maintenance)
            {
                throw new ParcelRegistrationConflictException(
                    "Truck in maintenance",
                    $"Truck '{targetTruck.TruckCode}' is currently in Maintenance and cannot be assigned active parcels.");
            }

            await ValidateTruckWeightCapacityForCodeAsync(parcel.Id, targetTruck, newWeightKg, ct);
        }

        if (shouldSyncRoute && route is null)
        {
            // Explicit clear of route assignment (SyncRouteAssignment = true, RouteId = null)
            if (existingActiveAssignments.Count > 0)
            {
                await EnsureNotLockedInConfirmedLoadPlanAsync(
                    parcel,
                    "cannot be unassigned from its route",
                    ct);
                _db.RouteStopParcels.RemoveRange(existingActiveAssignments);
            }

            var clearingTruck = !requestedTruckId.HasValue && !string.IsNullOrWhiteSpace(parcel.TruckId);
            var changingTruck = requestedTruck is not null &&
                !string.Equals(parcel.TruckId, requestedTruck.TruckCode, StringComparison.OrdinalIgnoreCase);
            if (clearingTruck || changingTruck)
            {
                await EnsureNotLockedInConfirmedLoadPlanAsync(
                    parcel,
                    "cannot change its truck assignment",
                    ct);
                parcel.TruckId = requestedTruck?.TruckCode;
            }
            return;
        }

        if (route is not null && stop is not null)
        {
            if (existingActiveAssignments.Any(sp => sp.RouteStopId != stop.Id) ||
                (!string.IsNullOrWhiteSpace(parcel.TruckId) &&
                 !string.Equals(parcel.TruckId, route.Truck.TruckCode, StringComparison.OrdinalIgnoreCase)))
            {
                await EnsureNotLockedInConfirmedLoadPlanAsync(
                    parcel,
                    "cannot be reassigned to another stop or truck",
                    ct);
            }

            parcel.TruckId = route.Truck.TruckCode;
            parcel.Destination = stop.Destination;
            parcel.DeliverySequence = stop.SequenceNumber;

            if (!existingActiveAssignments.Any(sp => sp.RouteStopId == stop.Id))
            {
                var toRemove = existingActiveAssignments.Where(sp => sp.RouteStopId != stop.Id).ToList();
                if (toRemove.Count > 0)
                    _db.RouteStopParcels.RemoveRange(toRemove);

                _db.RouteStopParcels.Add(new RouteStopParcel
                {
                    Id = Guid.NewGuid(),
                    RouteStopId = stop.Id,
                    ParcelId = parcel.Id,
                    AssignedAt = DateTimeOffset.UtcNow
                });
                route.UpdatedAt = DateTimeOffset.UtcNow;
            }
            return;
        }

        // Truck-only update without route
        if (targetTruck is not null)
        {
            if (existingActiveAssignments.Count > 0 &&
                !string.Equals(parcel.TruckId, targetTruck.TruckCode, StringComparison.OrdinalIgnoreCase))
            {
                throw new ParcelRegistrationConflictException(
                    "Parcel is on an active route stop",
                    $"Parcel '{parcel.TrackingNumber}' is assigned to an active route stop. Update or clear the route assignment together with the truck.");
            }

            if (!string.IsNullOrWhiteSpace(parcel.TruckId) &&
                !string.Equals(parcel.TruckId, targetTruck.TruckCode, StringComparison.OrdinalIgnoreCase))
            {
                await EnsureNotLockedInConfirmedLoadPlanAsync(
                    parcel,
                    "cannot change its truck assignment",
                    ct);
            }

            parcel.TruckId = targetTruck.TruckCode;
        }
    }

    private async Task EnsureNotLockedInConfirmedLoadPlanAsync(
        Parcel parcel,
        string actionDescription,
        CancellationToken ct)
    {
        var confirmedPlanCode = await _db.LoadingPlanItems
            .AsNoTracking()
            .Where(i =>
                i.IsPlaced &&
                i.ParcelId == parcel.Id &&
                (i.LoadingPlan!.Status == LoadingPlanStatus.Confirmed ||
                 i.LoadingPlan.Status == LoadingPlanStatus.Dispatched))
            .Select(i => i.LoadingPlan!.PlanCode)
            .FirstOrDefaultAsync(ct);

        if (confirmedPlanCode is not null)
        {
            throw new ParcelRegistrationConflictException(
                "Parcel is locked in a confirmed loading plan",
                $"Parcel '{parcel.TrackingNumber}' is placed in loading plan '{confirmedPlanCode}' and {actionDescription}.");
        }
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

        await ValidateTruckWeightCapacityForCodeAsync(parcel.Id, truck, newWeightKg, ct);
    }

    private async Task ValidateTruckWeightCapacityForCodeAsync(
        Guid parcelId,
        Truck truck,
        decimal newWeightKg,
        CancellationToken ct)
    {
        var otherActiveWeight = await _db.Parcels
            .AsNoTracking()
            .Where(p => p.TruckId == truck.TruckCode && p.Id != parcelId && p.Status != ParcelStatus.Delivered)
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

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Hubs;
using CubeTwin.Api.Models;

namespace CubeTwin.Api.Services;

public class AlertService : IAlertService
{
    private readonly CubeTwinDbContext _db;
    private readonly IControlTowerNotificationService? _notifications;

    public AlertService(CubeTwinDbContext db, IControlTowerNotificationService? notifications = null)
    {
        _db = db;
        _notifications = notifications;
    }

    public Task<PagedResponse<AlertSummaryItemResponse>> GetAlertsAsync(
        AlertQueryParameters query, CancellationToken ct = default) =>
        GetAlertsAsync(query, excludeAdminOnly: false, ct);

    public async Task<PagedResponse<AlertSummaryItemResponse>> GetAlertsAsync(
        AlertQueryParameters query, bool excludeAdminOnly, CancellationToken ct = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var q = _db.Alerts.AsNoTracking().AsQueryable();

        if (excludeAdminOnly)
        {
            q = q.Where(a =>
                !a.RoleRecipients.Any(r => r.Role == UserRole.SystemAdministrator) ||
                a.RoleRecipients.Any(r => r.Role != UserRole.SystemAdministrator));
        }

        if (query.Category.HasValue) q = q.Where(a => a.Category == query.Category.Value);
        if (query.AlertType.HasValue) q = q.Where(a => a.AlertType == query.AlertType.Value);
        if (query.Severity.HasValue) q = q.Where(a => a.Severity == query.Severity.Value);
        if (query.Status.HasValue) q = q.Where(a => a.Status == query.Status.Value);
        if (query.AssignedToRole.HasValue) q = q.Where(a => a.AssignedToRole == query.AssignedToRole.Value);
        if (query.ParcelId.HasValue) q = q.Where(a => a.ParcelId == query.ParcelId.Value);
        if (query.TruckId.HasValue) q = q.Where(a => a.TruckId == query.TruckId.Value);
        if (query.RouteId.HasValue) q = q.Where(a => a.RouteId == query.RouteId.Value);

        if (query.ActiveOnly == true)
        {
            q = q.Where(a => a.Status == AlertStatus.New ||
                             a.Status == AlertStatus.Acknowledged ||
                             a.Status == AlertStatus.Assigned ||
                             a.Status == AlertStatus.InProgress);
        }

        if (query.RecipientRole.HasValue)
        {
            var role = query.RecipientRole.Value;
            q = q.Where(a => a.RoleRecipients.Any(r => r.Role == role));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLower();
            q = q.Where(a =>
                a.AlertCode.ToLower().Contains(term) ||
                a.Title.ToLower().Contains(term) ||
                a.Message.ToLower().Contains(term) ||
                (a.ParcelTrackingNumberSnapshot != null && a.ParcelTrackingNumberSnapshot.ToLower().Contains(term)) ||
                (a.TruckCodeSnapshot != null && a.TruckCodeSnapshot.ToLower().Contains(term)) ||
                (a.RouteCodeSnapshot != null && a.RouteCodeSnapshot.ToLower().Contains(term)));
        }

        var totalCount = await q.CountAsync(ct);

        var items = await q
            .OrderByDescending(a => a.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new AlertSummaryItemResponse
            {
                Id = a.Id,
                AlertCode = a.AlertCode,
                Category = a.Category,
                AlertType = a.AlertType,
                Severity = a.Severity,
                Status = a.Status,
                Title = a.Title,
                Message = a.Message,
                DedupeKey = a.DedupeKey,
                ParcelId = a.ParcelId,
                ParcelTrackingNumber = a.ParcelTrackingNumberSnapshot,
                TruckId = a.TruckId,
                TruckCode = a.TruckCodeSnapshot,
                RouteId = a.RouteId,
                RouteCode = a.RouteCodeSnapshot,
                RouteStopId = a.RouteStopId,
                RouteStopName = a.RouteStopNameSnapshot,
                AssignedToRole = a.AssignedToRole,
                AssignedToUserId = a.AssignedToUserId,
                AssignedToDisplayName = a.AssignedToDisplayName,
                RecipientRoles = a.RoleRecipients.OrderBy(r => r.Role).Select(r => r.Role).ToList(),
                EscalationLevel = a.EscalationLevel,
                LastEscalatedAt = a.LastEscalatedAt,
                CreatedAt = a.CreatedAt,
                UpdatedAt = a.UpdatedAt
            })
            .ToListAsync(ct);

        return new PagedResponse<AlertSummaryItemResponse>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public Task<AlertServiceResult<AlertDetailResponse>> GetAlertByIdAsync(
        Guid id, CancellationToken ct = default) =>
        GetAlertByIdAsync(id, excludeAdminOnly: false, ct);

    public async Task<AlertServiceResult<AlertDetailResponse>> GetAlertByIdAsync(
        Guid id, bool excludeAdminOnly, CancellationToken ct = default)
    {
        var detail = await ProjectDetailAsync(id, ct);
        if (detail is null)
            return AlertServiceResult<AlertDetailResponse>.NotFound("Alert not found", $"No alert exists with id '{id}'.");

        if (excludeAdminOnly && IsAdminOnlyRecipients(detail.RecipientRoles))
            return AlertServiceResult<AlertDetailResponse>.Forbidden("Access denied", "Operators cannot access SystemAdministrator-only alerts.");

        return AlertServiceResult<AlertDetailResponse>.Ok(detail);
    }

    public Task<AlertSummaryResponse> GetSummaryAsync(UserRole? role = null, CancellationToken ct = default) =>
        GetSummaryAsync(role, excludeAdminOnly: false, ct);

    public async Task<AlertSummaryResponse> GetSummaryAsync(UserRole? role, bool excludeAdminOnly, CancellationToken ct = default)
    {
        var q = _db.Alerts.AsNoTracking().AsQueryable();
        if (excludeAdminOnly)
        {
            q = q.Where(a =>
                !a.RoleRecipients.Any(r => r.Role == UserRole.SystemAdministrator) ||
                a.RoleRecipients.Any(r => r.Role != UserRole.SystemAdministrator));
        }
        if (role.HasValue)
        {
            var r = role.Value;
            q = q.Where(a => a.RoleRecipients.Any(rec => rec.Role == r));
        }

        var rows = await q.Select(a => new { a.Status, a.Severity }).ToListAsync(ct);
        var activeRows = rows.Where(r => IsActiveStatus(r.Status)).ToList();

        return new AlertSummaryResponse
        {
            TotalCount = rows.Count,
            ActiveCount = activeRows.Count,
            NewCount = rows.Count(r => r.Status == AlertStatus.New),
            AcknowledgedCount = rows.Count(r => r.Status == AlertStatus.Acknowledged),
            AssignedCount = rows.Count(r => r.Status == AlertStatus.Assigned),
            InProgressCount = rows.Count(r => r.Status == AlertStatus.InProgress),
            ResolvedCount = rows.Count(r => r.Status == AlertStatus.Resolved),
            DismissedCount = rows.Count(r => r.Status == AlertStatus.Dismissed),
            CriticalActiveCount = activeRows.Count(r => r.Severity == AlertSeverity.Critical),
            HighActiveCount = activeRows.Count(r => r.Severity == AlertSeverity.High),
            MediumActiveCount = activeRows.Count(r => r.Severity == AlertSeverity.Medium),
            LowActiveCount = activeRows.Count(r => r.Severity == AlertSeverity.Low)
        };
    }

    public async Task<AlertServiceResult<AlertDetailResponse>> CreateAlertAsync(
        CreateAlertRequest request, CancellationToken ct = default)
    {
        if (request.Category is null || !Enum.IsDefined(request.Category.Value))
            return AlertServiceResult<AlertDetailResponse>.Validation(nameof(request.Category),
                "Category must be one of: Parcel, Truck, Route, Vision, System.");

        if (request.AlertType is null || !Enum.IsDefined(request.AlertType.Value))
            return AlertServiceResult<AlertDetailResponse>.Validation(nameof(request.AlertType),
                "AlertType is not a recognized alert type.");

        if (request.Severity is null || !Enum.IsDefined(request.Severity.Value))
            return AlertServiceResult<AlertDetailResponse>.Validation(nameof(request.Severity),
                "Severity must be one of: Critical, High, Medium, Low.");

        if (request.ActorRole.HasValue && !Enum.IsDefined(request.ActorRole.Value))
            return AlertServiceResult<AlertDetailResponse>.Validation(nameof(request.ActorRole),
                "ActorRole is not a recognized role.");

        if (request.RecipientRoles is not null && request.RecipientRoles.Any(r => !Enum.IsDefined(r)))
            return AlertServiceResult<AlertDetailResponse>.Validation(nameof(request.RecipientRoles),
                "One or more recipient roles are invalid.");

        if (request.RecipientRoles is not null && request.RecipientRoles.Any(r => !IsActiveAlertRole(r)))
            return AlertServiceResult<AlertDetailResponse>.Validation(nameof(request.RecipientRoles),
                "Legacy roles (Dispatcher, ManagementViewer) cannot be targeted for alerts. Use SystemAdministrator, OperationsSupervisor, WarehouseOperator, or DeliveryDriver.");

        // Validate optional operational references and capture historical snapshots.
        string? parcelSnapshot = null;
        if (request.ParcelId.HasValue)
        {
            var parcel = await _db.Parcels.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == request.ParcelId.Value, ct);
            if (parcel is null)
                return AlertServiceResult<AlertDetailResponse>.Validation(nameof(request.ParcelId),
                    $"Parcel '{request.ParcelId.Value}' does not exist.");
            parcelSnapshot = parcel.TrackingNumber;
        }

        string? truckSnapshot = null;
        if (request.TruckId.HasValue)
        {
            var truck = await _db.Trucks.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == request.TruckId.Value, ct);
            if (truck is null)
                return AlertServiceResult<AlertDetailResponse>.Validation(nameof(request.TruckId),
                    $"Truck '{request.TruckId.Value}' does not exist.");
            truckSnapshot = truck.TruckCode;
        }

        string? routeSnapshot = null;
        if (request.RouteId.HasValue)
        {
            var route = await _db.Routes.AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == request.RouteId.Value, ct);
            if (route is null)
                return AlertServiceResult<AlertDetailResponse>.Validation(nameof(request.RouteId),
                    $"Route '{request.RouteId.Value}' does not exist.");
            routeSnapshot = route.RouteCode;
        }

        string? stopSnapshot = null;
        if (request.RouteStopId.HasValue)
        {
            var stop = await _db.RouteStops.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == request.RouteStopId.Value, ct);
            if (stop is null)
                return AlertServiceResult<AlertDetailResponse>.Validation(nameof(request.RouteStopId),
                    $"Route stop '{request.RouteStopId.Value}' does not exist.");
            if (request.RouteId.HasValue && stop.RouteId != request.RouteId.Value)
                return AlertServiceResult<AlertDetailResponse>.Validation(nameof(request.RouteStopId),
                    $"Route stop '{request.RouteStopId.Value}' does not belong to route '{request.RouteId.Value}'.");
            stopSnapshot = stop.StopName;
        }

        var dedupeKey = NormalizeDedupeKey(request);

        // Fast-path duplicate check before opening a write transaction.
        if (dedupeKey is not null)
        {
            var existingId = await FindActiveAlertIdByDedupeKeyAsync(dedupeKey, ct);
            if (existingId.HasValue)
            {
                var existingDetail = await ProjectDetailAsync(existingId.Value, ct);
                if (existingDetail is not null)
                    return AlertServiceResult<AlertDetailResponse>.Ok(existingDetail, deduplicated: true);
            }
        }

        var recipients = (request.RecipientRoles is { Count: > 0 }
                ? request.RecipientRoles
                : GetDefaultRecipientRoles(request.AlertType.Value, request.Category.Value, request.IsTechnicalFailure))
            .Distinct()
            .ToList();

        var now = DateTimeOffset.UtcNow;
        var alertId = Guid.NewGuid();
        var alertCode = $"ALT-{now:yyyyMMdd}-{alertId.ToString("N")[..6].ToUpperInvariant()}";

        var alert = new Alert
        {
            Id = alertId,
            AlertCode = alertCode,
            Category = request.Category.Value,
            AlertType = request.AlertType.Value,
            Severity = request.Severity.Value,
            Status = AlertStatus.New,
            Title = request.Title.Trim(),
            Message = request.Message.Trim(),
            DedupeKey = dedupeKey,
            ParcelId = request.ParcelId,
            ParcelTrackingNumberSnapshot = parcelSnapshot,
            TruckId = request.TruckId,
            TruckCodeSnapshot = truckSnapshot,
            RouteId = request.RouteId,
            RouteCodeSnapshot = routeSnapshot,
            RouteStopId = request.RouteStopId,
            RouteStopNameSnapshot = stopSnapshot,
            CreatedAt = now,
            UpdatedAt = now,
            CreatedByRole = request.ActorRole,
            CreatedByUserId = request.ActorUserId
        };

        Guid? driverRecipientUserId = null;
        if (recipients.Contains(UserRole.DeliveryDriver))
        {
            var resolvedDriver = await ResolveDriverRecipientForAlertAsync(
                explicitUserId: null,
                request.TruckId,
                request.RouteId,
                request.RouteStopId,
                request.ParcelId,
                ct);
            if (resolvedDriver is null)
            {
                return AlertServiceResult<AlertDetailResponse>.Validation(
                    nameof(request.RecipientRoles),
                    "Cannot notify DeliveryDriver because no active driver account could be resolved from the alert's truck, route, stop, or parcel.");
            }
            driverRecipientUserId = resolvedDriver.UserId;
        }

        var ownsTransaction = _db.Database.CurrentTransaction is null;
        await using var transaction = await BeginOwnedTransactionIfRelationalAsync(ct);

        _db.Alerts.Add(alert);

        var addedRecipients = new List<AlertRoleRecipient>(recipients.Count);
        var addedNotifications = new List<AlertNotification>(recipients.Count);
        foreach (var role in recipients)
        {
            var recipient = new AlertRoleRecipient
            {
                Id = Guid.NewGuid(),
                AlertId = alertId,
                Role = role,
                AssignedAt = now
            };
            addedRecipients.Add(recipient);
            _db.AlertRoleRecipients.Add(recipient);

            var notification = new AlertNotification
            {
                Id = Guid.NewGuid(),
                AlertId = alertId,
                RecipientRole = role,
                RecipientUserId = role == UserRole.DeliveryDriver ? driverRecipientUserId : null,
                Title = alert.Title,
                Message = alert.Message,
                IsRead = false,
                CreatedAt = now
            };
            addedNotifications.Add(notification);
            _db.AlertNotifications.Add(notification);
        }

        var createdHistory = new AlertActivityHistory
        {
            Id = Guid.NewGuid(),
            AlertId = alertId,
            Action = AlertAction.Created,
            FromStatus = null,
            ToStatus = AlertStatus.New,
            ActorRole = request.ActorRole,
            ActorUserId = request.ActorUserId,
            ActorDisplayName = TrimOrNull(request.ActorDisplayName),
            Notes = $"Alert created ({alert.AlertType}).",
            CreatedAt = now
        };
        _db.AlertActivityHistory.Add(createdHistory);

        var currentTx = _db.Database.CurrentTransaction;
        var useSavepoint = !ownsTransaction
            && dedupeKey is not null
            && currentTx is not null
            && currentTx.SupportsSavepoints;
        var savepointName = useSavepoint ? $"alert_dedupe_{alertId:N}" : null;

        if (useSavepoint && currentTx is not null)
            await currentTx.CreateSavepointAsync(savepointName!, ct);

        try
        {
            await _db.SaveChangesAsync(ct);

            if (useSavepoint && currentTx is not null)
                await currentTx.ReleaseSavepointAsync(savepointName!, ct);

            if (transaction is not null)
                await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (dedupeKey is not null && IsActiveDedupeUniqueViolation(ex))
        {
            if (ownsTransaction)
            {
                if (transaction is not null)
                    await transaction.RollbackAsync(ct);
                _db.ChangeTracker.Clear();
            }
            else
            {
                if (useSavepoint && currentTx is not null)
                    await currentTx.RollbackToSavepointAsync(savepointName!, ct);

                DetachCreatedAlertEntries(alert, addedRecipients, addedNotifications, createdHistory);
            }

            var racedId = await FindActiveAlertIdByDedupeKeyAsync(dedupeKey, ct);
            if (racedId.HasValue)
            {
                var racedDetail = await ProjectDetailAsync(racedId.Value, ct);
                if (racedDetail is not null)
                    return AlertServiceResult<AlertDetailResponse>.Ok(racedDetail, deduplicated: true);
            }
            throw;
        }

        var createdDetail = (await ProjectDetailAsync(alertId, ct))!;
        if (ownsTransaction)
        {
            await PublishAlertEventAsync(
                "AlertCreated",
                createdDetail.Id,
                createdDetail.AlertCode,
                createdDetail.RecipientRoles,
                $"Alert {createdDetail.AlertCode} created.",
                ct);
        }
        return AlertServiceResult<AlertDetailResponse>.Created(createdDetail);
    }

    public Task<AlertServiceResult<AlertDetailResponse>> RaiseParcelProcessingFailedAsync(
        Guid? parcelId, string? trackingNumber, string reason, bool isTechnicalFailure, CancellationToken ct = default)
    {
        var label = string.IsNullOrWhiteSpace(trackingNumber) ? "parcel" : $"parcel {trackingNumber.Trim()}";
        var keySuffix = parcelId.HasValue
            ? parcelId.Value.ToString("D")
            : (!string.IsNullOrWhiteSpace(trackingNumber) ? trackingNumber.Trim().ToUpperInvariant() : "general");

        return CreateAlertAsync(new CreateAlertRequest
        {
            Category = isTechnicalFailure ? AlertCategory.System : AlertCategory.Parcel,
            AlertType = AlertType.ParcelProcessingFailed,
            Severity = AlertSeverity.High,
            Title = $"Processing failed for {label}",
            Message = reason.Trim(),
            DedupeKey = $"ParcelProcessingFailed:{keySuffix}",
            ParcelId = parcelId,
            IsTechnicalFailure = isTechnicalFailure
        }, ct);
    }

    public Task<AlertServiceResult<AlertDetailResponse>> RaiseParcelDimensionDetectionFailedAsync(
        Guid? parcelId, string? trackingNumber, string reason, CancellationToken ct = default)
    {
        var label = string.IsNullOrWhiteSpace(trackingNumber) ? "parcel" : $"parcel {trackingNumber.Trim()}";
        var keySuffix = parcelId.HasValue
            ? parcelId.Value.ToString("D")
            : (!string.IsNullOrWhiteSpace(trackingNumber) ? trackingNumber.Trim().ToUpperInvariant() : "unknown");

        return CreateAlertAsync(new CreateAlertRequest
        {
            Category = AlertCategory.Parcel,
            AlertType = AlertType.ParcelDimensionDetectionFailed,
            Severity = AlertSeverity.High,
            Title = $"Dimension detection failed for {label}",
            Message = reason.Trim(),
            DedupeKey = $"ParcelDimensionDetectionFailed:{keySuffix}",
            ParcelId = parcelId
        }, ct);
    }

    public Task<AlertServiceResult<AlertDetailResponse>> RaiseParcelDimensionVerificationRequiredAsync(
        Guid parcelId, string trackingNumber, string reason, CancellationToken ct = default)
    {
        return CreateAlertAsync(new CreateAlertRequest
        {
            Category = AlertCategory.Parcel,
            AlertType = AlertType.ParcelDimensionVerificationRequired,
            Severity = AlertSeverity.Medium,
            Title = $"Dimension verification required for parcel {trackingNumber.Trim()}",
            Message = reason.Trim(),
            DedupeKey = $"ParcelDimensionVerificationRequired:{parcelId:D}",
            ParcelId = parcelId
        }, ct);
    }

    public async Task ResolveActiveAlertByDedupeKeyAsync(
        string dedupeKey, string resolutionNotes, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(dedupeKey)) return;

        var normalizedKey = dedupeKey.Trim();
        var existing = await _db.Alerts
            .FirstOrDefaultAsync(a => a.DedupeKey == normalizedKey &&
                                      (a.Status == AlertStatus.New ||
                                       a.Status == AlertStatus.Acknowledged ||
                                       a.Status == AlertStatus.Assigned ||
                                       a.Status == AlertStatus.InProgress), ct);

        if (existing is null) return;

        var now = DateTimeOffset.UtcNow;
        var fromStatus = existing.Status;
        var notes = string.IsNullOrWhiteSpace(resolutionNotes)
            ? "Automatically resolved after operational verification."
            : resolutionNotes.Trim();

        existing.Status = AlertStatus.Resolved;
        existing.ResolvedAt = now;
        existing.ResolutionNotes = notes;
        existing.UpdatedAt = now;

        _db.AlertActivityHistory.Add(new AlertActivityHistory
        {
            Id = Guid.NewGuid(),
            AlertId = existing.Id,
            Action = AlertAction.Resolved,
            FromStatus = fromStatus,
            ToStatus = AlertStatus.Resolved,
            Notes = notes,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
    }

    public async Task SyncTruckCapacityAlertAsync(string truckCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(truckCode)) return;

        var normalizedCode = truckCode.Trim().ToUpperInvariant();
        var truck = await _db.Trucks.AsNoTracking()
            .FirstOrDefaultAsync(t => t.TruckCode == normalizedCode, ct);
        if (truck is null || truck.MaxWeightCapacity <= 0) return;

        var assignedWeight = await _db.Parcels
            .Where(p => p.TruckId == truck.TruckCode && p.Status != ParcelStatus.Delivered)
            .SumAsync(p => p.Weight, ct);

        var utilizationPercent = (assignedWeight / truck.MaxWeightCapacity) * 100m;
        var remainingWeight = Math.Max(0m, truck.MaxWeightCapacity - assignedWeight);
        var dedupeKey = $"TruckWeightCapacityNearLimit:{truck.Id:D}";

        var existing = await _db.Alerts
            .FirstOrDefaultAsync(a => a.DedupeKey == dedupeKey &&
                                      (a.Status == AlertStatus.New ||
                                       a.Status == AlertStatus.Acknowledged ||
                                       a.Status == AlertStatus.Assigned ||
                                       a.Status == AlertStatus.InProgress), ct);

        // Below 90%: auto-resolve any obsolete active capacity alert so no stale warning remains.
        if (utilizationPercent < 90m)
        {
            if (existing is null) return;

            var now = DateTimeOffset.UtcNow;
            var fromStatus = existing.Status;
            var notes = $"Truck '{truck.TruckCode}' weight utilization dropped to {utilizationPercent:0.#}% " +
                        $"({assignedWeight} / {truck.MaxWeightCapacity} kg), below the 90% alert threshold.";

            existing.Status = AlertStatus.Resolved;
            existing.ResolvedAt = now;
            existing.ResolutionNotes = notes;
            existing.UpdatedAt = now;

            _db.AlertActivityHistory.Add(new AlertActivityHistory
            {
                Id = Guid.NewGuid(),
                AlertId = existing.Id,
                Action = AlertAction.Resolved,
                FromStatus = fromStatus,
                ToStatus = AlertStatus.Resolved,
                Notes = notes,
                CreatedAt = now
            });

            await _db.SaveChangesAsync(ct);
            return;
        }

        var targetSeverity = utilizationPercent >= 95m ? AlertSeverity.High : AlertSeverity.Medium;
        var title = targetSeverity == AlertSeverity.High
            ? $"Truck {truck.TruckCode} weight capacity critical ({utilizationPercent:0.#}%)"
            : $"Truck {truck.TruckCode} weight capacity near limit ({utilizationPercent:0.#}%)";
        var message = $"Truck '{truck.TruckCode}' is at {utilizationPercent:0.#}% weight capacity " +
                      $"({assignedWeight} / {truck.MaxWeightCapacity} kg; {remainingWeight} kg remaining).";

        if (existing is null)
        {
            await CreateAlertAsync(new CreateAlertRequest
            {
                Category = AlertCategory.Truck,
                AlertType = AlertType.TruckWeightCapacityNearLimit,
                Severity = targetSeverity,
                Title = title,
                Message = message,
                DedupeKey = dedupeKey,
                TruckId = truck.Id
            }, ct);
            return;
        }

        // Update existing active alert to reflect the latest capacity state and upgrade severity if needed.
        var previousSeverity = existing.Severity;
        var upgradedToHigh = previousSeverity != AlertSeverity.High && targetSeverity == AlertSeverity.High;
        var updatedNow = DateTimeOffset.UtcNow;

        existing.Title = title;
        existing.Message = message;
        existing.Severity = targetSeverity;
        existing.UpdatedAt = updatedNow;

        if (upgradedToHigh)
        {
            existing.EscalationLevel++;
            existing.LastEscalatedAt = updatedNow;

            _db.AlertActivityHistory.Add(new AlertActivityHistory
            {
                Id = Guid.NewGuid(),
                AlertId = existing.Id,
                Action = AlertAction.Escalated,
                FromStatus = existing.Status,
                ToStatus = existing.Status,
                Notes = $"Severity upgraded from {previousSeverity} to {targetSeverity}: {message}",
                CreatedAt = updatedNow
            });

            foreach (var role in new[] { UserRole.WarehouseOperator, UserRole.OperationsSupervisor })
            {
                _db.AlertNotifications.Add(new AlertNotification
                {
                    Id = Guid.NewGuid(),
                    AlertId = existing.Id,
                    RecipientRole = role,
                    Title = title,
                    Message = message,
                    IsRead = false,
                    CreatedAt = updatedNow
                });
            }
        }

        await _db.SaveChangesAsync(ct);
    }

    public async Task<AlertServiceResult<AlertDetailResponse>> AcknowledgeAsync(
        Guid id, AlertActionRequest request, CancellationToken ct = default)
    {
        var actorError = ValidateOptionalRole(request.ActorRole, nameof(request.ActorRole));
        if (actorError is not null) return actorError;

        var alert = await _db.Alerts.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (alert is null) return AlertNotFound(id);

        if (alert.Status != AlertStatus.New)
        {
            return AlertServiceResult<AlertDetailResponse>.Conflict("Invalid alert transition",
                $"Alert '{alert.AlertCode}' has status {alert.Status} and can only be acknowledged from New.");
        }

        var now = DateTimeOffset.UtcNow;
        var fromStatus = alert.Status;

        var ownsTransaction = _db.Database.CurrentTransaction is null;
        await using var transaction = await BeginOwnedTransactionIfRelationalAsync(ct);

        alert.Status = AlertStatus.Acknowledged;
        alert.AcknowledgedAt = now;
        alert.AcknowledgedByRole = request.ActorRole;
        alert.AcknowledgedByUserId = request.ActorUserId;
        alert.UpdatedAt = now;

        _db.AlertActivityHistory.Add(new AlertActivityHistory
        {
            Id = Guid.NewGuid(),
            AlertId = alert.Id,
            Action = AlertAction.Acknowledged,
            FromStatus = fromStatus,
            ToStatus = AlertStatus.Acknowledged,
            ActorRole = request.ActorRole,
            ActorUserId = request.ActorUserId,
            ActorDisplayName = TrimOrNull(request.ActorDisplayName),
            Notes = TrimOrNull(request.Notes),
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);

        var detail = (await ProjectDetailAsync(id, ct))!;
        if (ownsTransaction)
        {
            await PublishAlertEventAsync(
                "AlertAcknowledged",
                detail.Id,
                detail.AlertCode,
                detail.RecipientRoles,
                $"Alert {detail.AlertCode} acknowledged.",
                ct);
        }
        return AlertServiceResult<AlertDetailResponse>.Ok(detail);
    }

    public Task<AlertServiceResult<AlertDetailResponse>> AssignAsync(
        Guid id, AssignAlertRequest request, CancellationToken ct = default) =>
        AssignInternalAsync(id, request, isReassign: false, ct);

    public Task<AlertServiceResult<AlertDetailResponse>> ReassignAsync(
        Guid id, AssignAlertRequest request, CancellationToken ct = default) =>
        AssignInternalAsync(id, request, isReassign: true, ct);

    private async Task<AlertServiceResult<AlertDetailResponse>> AssignInternalAsync(
        Guid id, AssignAlertRequest request, bool isReassign, CancellationToken ct)
    {
        if (request.AssignedToRole is null || !Enum.IsDefined(request.AssignedToRole.Value))
            return AlertServiceResult<AlertDetailResponse>.Validation(nameof(request.AssignedToRole),
                "AssignedToRole must be a valid UserRole.");

        if (!IsActiveAlertRole(request.AssignedToRole.Value))
            return AlertServiceResult<AlertDetailResponse>.Validation(nameof(request.AssignedToRole),
                "Legacy roles (Dispatcher, ManagementViewer) cannot be assigned alerts. Use SystemAdministrator, OperationsSupervisor, WarehouseOperator, or DeliveryDriver.");

        var actorError = ValidateOptionalRole(request.ActorRole, nameof(request.ActorRole));
        if (actorError is not null) return actorError;

        var alert = await _db.Alerts
            .Include(a => a.RoleRecipients)
            .FirstOrDefaultAsync(a => a.Id == id, ct);
        if (alert is null) return AlertNotFound(id);

        if (!IsActiveStatus(alert.Status))
        {
            return AlertServiceResult<AlertDetailResponse>.Conflict("Alert is closed",
                $"Alert '{alert.AlertCode}' is {alert.Status} and cannot be {(isReassign ? "reassigned" : "assigned")}.");
        }

        if (!isReassign && alert.Status is not (AlertStatus.New or AlertStatus.Acknowledged))
        {
            return AlertServiceResult<AlertDetailResponse>.Conflict("Alert already assigned",
                $"Alert '{alert.AlertCode}' is already {alert.Status}. Use the reassign endpoint instead.");
        }

        if (isReassign && alert.Status is not (AlertStatus.Assigned or AlertStatus.InProgress))
        {
            return AlertServiceResult<AlertDetailResponse>.Conflict("Alert is not assigned",
                $"Alert '{alert.AlertCode}' has status {alert.Status} and must be Assigned or InProgress before reassigning.");
        }

        var now = DateTimeOffset.UtcNow;
        var fromStatus = alert.Status;
        var targetRole = request.AssignedToRole.Value;
        var toStatus = isReassign && alert.Status == AlertStatus.InProgress
            ? AlertStatus.InProgress
            : AlertStatus.Assigned;

        var resolvedTargetUserId = request.AssignedToUserId;
        var resolvedTargetDisplayName = TrimOrNull(request.AssignedToDisplayName);
        if (targetRole == UserRole.DeliveryDriver)
        {
            var resolvedDriver = await ResolveDriverRecipientForAlertAsync(
                request.AssignedToUserId,
                alert.TruckId,
                alert.RouteId,
                alert.RouteStopId,
                alert.ParcelId,
                ct);
            if (resolvedDriver is null)
            {
                return AlertServiceResult<AlertDetailResponse>.Validation(
                    nameof(request.AssignedToUserId),
                    "Cannot assign alert to DeliveryDriver because no active driver account could be resolved. Link the alert to a truck or route with an active driver account, or specify a valid driver user.");
            }
            resolvedTargetUserId = resolvedDriver.UserId;
            resolvedTargetDisplayName ??= resolvedDriver.DisplayName;
        }

        var ownsTransaction = _db.Database.CurrentTransaction is null;
        await using var transaction = await BeginOwnedTransactionIfRelationalAsync(ct);

        alert.Status = toStatus;
        alert.AssignedToRole = targetRole;
        alert.AssignedToUserId = resolvedTargetUserId;
        alert.AssignedToDisplayName = resolvedTargetDisplayName;
        alert.UpdatedAt = now;

        if (!alert.RoleRecipients.Any(r => r.Role == targetRole))
        {
            _db.AlertRoleRecipients.Add(new AlertRoleRecipient
            {
                Id = Guid.NewGuid(),
                AlertId = alert.Id,
                Role = targetRole,
                AssignedAt = now
            });
        }

        _db.AlertNotifications.Add(new AlertNotification
        {
            Id = Guid.NewGuid(),
            AlertId = alert.Id,
            RecipientRole = targetRole,
            RecipientUserId = resolvedTargetUserId,
            Title = $"{(isReassign ? "Reassigned" : "Assigned")}: {alert.Title}",
            Message = alert.Message,
            IsRead = false,
            CreatedAt = now
        });

        _db.AlertActivityHistory.Add(new AlertActivityHistory
        {
            Id = Guid.NewGuid(),
            AlertId = alert.Id,
            Action = isReassign ? AlertAction.Reassigned : AlertAction.Assigned,
            FromStatus = fromStatus,
            ToStatus = toStatus,
            ActorRole = request.ActorRole,
            ActorUserId = request.ActorUserId,
            ActorDisplayName = TrimOrNull(request.ActorDisplayName),
            TargetRole = targetRole,
            TargetUserId = resolvedTargetUserId,
            Notes = TrimOrNull(request.Notes),
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);

        var detail = (await ProjectDetailAsync(id, ct))!;
        if (ownsTransaction)
        {
            await PublishAlertEventAsync(
                isReassign ? "AlertReassigned" : "AlertAssigned",
                detail.Id,
                detail.AlertCode,
                detail.RecipientRoles,
                $"Alert {detail.AlertCode} {(isReassign ? "reassigned" : "assigned")}.",
                ct);
        }
        return AlertServiceResult<AlertDetailResponse>.Ok(detail);
    }

    public async Task<AlertServiceResult<AlertDetailResponse>> StartAsync(
        Guid id, AlertActionRequest request, CancellationToken ct = default)
    {
        var actorError = ValidateOptionalRole(request.ActorRole, nameof(request.ActorRole));
        if (actorError is not null) return actorError;

        var alert = await _db.Alerts.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (alert is null) return AlertNotFound(id);

        if (alert.Status is not (AlertStatus.New or AlertStatus.Acknowledged or AlertStatus.Assigned))
        {
            return AlertServiceResult<AlertDetailResponse>.Conflict("Invalid alert transition",
                $"Alert '{alert.AlertCode}' has status {alert.Status} and cannot be started.");
        }

        var now = DateTimeOffset.UtcNow;
        var fromStatus = alert.Status;

        var ownsTransaction = _db.Database.CurrentTransaction is null;
        await using var transaction = await BeginOwnedTransactionIfRelationalAsync(ct);

        alert.Status = AlertStatus.InProgress;
        alert.StartedAt ??= now;
        alert.UpdatedAt = now;

        _db.AlertActivityHistory.Add(new AlertActivityHistory
        {
            Id = Guid.NewGuid(),
            AlertId = alert.Id,
            Action = AlertAction.Started,
            FromStatus = fromStatus,
            ToStatus = AlertStatus.InProgress,
            ActorRole = request.ActorRole,
            ActorUserId = request.ActorUserId,
            ActorDisplayName = TrimOrNull(request.ActorDisplayName),
            Notes = TrimOrNull(request.Notes),
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);

        var detail = (await ProjectDetailAsync(id, ct))!;
        if (ownsTransaction)
        {
            await PublishAlertEventAsync(
                "AlertStarted",
                detail.Id,
                detail.AlertCode,
                detail.RecipientRoles,
                $"Alert {detail.AlertCode} started.",
                ct);
        }
        return AlertServiceResult<AlertDetailResponse>.Ok(detail);
    }

    public async Task<AlertServiceResult<AlertDetailResponse>> ResolveAsync(
        Guid id, ResolveAlertRequest request, CancellationToken ct = default)
    {
        var notes = request.ResolutionNotes?.Trim();
        if (string.IsNullOrWhiteSpace(notes))
            return AlertServiceResult<AlertDetailResponse>.Validation(nameof(request.ResolutionNotes),
                "Resolution notes are required when resolving an alert.");

        var actorError = ValidateOptionalRole(request.ActorRole, nameof(request.ActorRole));
        if (actorError is not null) return actorError;

        var alert = await _db.Alerts.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (alert is null) return AlertNotFound(id);

        if (!IsActiveStatus(alert.Status))
        {
            return AlertServiceResult<AlertDetailResponse>.Conflict("Alert is closed",
                $"Alert '{alert.AlertCode}' is already {alert.Status} and cannot be resolved.");
        }

        var now = DateTimeOffset.UtcNow;
        var fromStatus = alert.Status;

        var ownsTransaction = _db.Database.CurrentTransaction is null;
        await using var transaction = await BeginOwnedTransactionIfRelationalAsync(ct);

        alert.Status = AlertStatus.Resolved;
        alert.ResolvedAt = now;
        alert.ResolvedByRole = request.ActorRole;
        alert.ResolvedByUserId = request.ActorUserId;
        alert.ResolutionNotes = notes;
        alert.UpdatedAt = now;

        _db.AlertActivityHistory.Add(new AlertActivityHistory
        {
            Id = Guid.NewGuid(),
            AlertId = alert.Id,
            Action = AlertAction.Resolved,
            FromStatus = fromStatus,
            ToStatus = AlertStatus.Resolved,
            ActorRole = request.ActorRole,
            ActorUserId = request.ActorUserId,
            ActorDisplayName = TrimOrNull(request.ActorDisplayName),
            Notes = notes,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);

        var detail = (await ProjectDetailAsync(id, ct))!;
        if (ownsTransaction)
        {
            await PublishAlertEventAsync(
                "AlertResolved",
                detail.Id,
                detail.AlertCode,
                detail.RecipientRoles,
                $"Alert {detail.AlertCode} resolved.",
                ct);
        }
        return AlertServiceResult<AlertDetailResponse>.Ok(detail);
    }

    public async Task<AlertServiceResult<AlertDetailResponse>> DismissAsync(
        Guid id, DismissAlertRequest request, CancellationToken ct = default)
    {
        var reason = request.DismissalReason?.Trim();
        if (string.IsNullOrWhiteSpace(reason))
            return AlertServiceResult<AlertDetailResponse>.Validation(nameof(request.DismissalReason),
                "A dismissal reason is required when dismissing an alert.");

        var actorError = ValidateOptionalRole(request.ActorRole, nameof(request.ActorRole));
        if (actorError is not null) return actorError;

        var alert = await _db.Alerts.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (alert is null) return AlertNotFound(id);

        if (!IsActiveStatus(alert.Status))
        {
            return AlertServiceResult<AlertDetailResponse>.Conflict("Alert is closed",
                $"Alert '{alert.AlertCode}' is already {alert.Status} and cannot be dismissed.");
        }

        var now = DateTimeOffset.UtcNow;
        var fromStatus = alert.Status;

        var ownsTransaction = _db.Database.CurrentTransaction is null;
        await using var transaction = await BeginOwnedTransactionIfRelationalAsync(ct);

        alert.Status = AlertStatus.Dismissed;
        alert.DismissedAt = now;
        alert.DismissedByRole = request.ActorRole;
        alert.DismissedByUserId = request.ActorUserId;
        alert.DismissalReason = reason;
        alert.UpdatedAt = now;

        _db.AlertActivityHistory.Add(new AlertActivityHistory
        {
            Id = Guid.NewGuid(),
            AlertId = alert.Id,
            Action = AlertAction.Dismissed,
            FromStatus = fromStatus,
            ToStatus = AlertStatus.Dismissed,
            ActorRole = request.ActorRole,
            ActorUserId = request.ActorUserId,
            ActorDisplayName = TrimOrNull(request.ActorDisplayName),
            Notes = reason,
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);

        var detail = (await ProjectDetailAsync(id, ct))!;
        if (ownsTransaction)
        {
            await PublishAlertEventAsync(
                "AlertDismissed",
                detail.Id,
                detail.AlertCode,
                detail.RecipientRoles,
                $"Alert {detail.AlertCode} dismissed.",
                ct);
        }
        return AlertServiceResult<AlertDetailResponse>.Ok(detail);
    }

    public async Task<AlertServiceResult<AlertDetailResponse>> EscalateAsync(
        Guid id, EscalateAlertRequest request, CancellationToken ct = default)
    {
        var actorError = ValidateOptionalRole(request.ActorRole, nameof(request.ActorRole));
        if (actorError is not null) return actorError;

        var targetError = ValidateOptionalRole(request.EscalateToRole, nameof(request.EscalateToRole));
        if (targetError is not null) return targetError;

        if (request.EscalateToRole.HasValue && !IsActiveAlertRole(request.EscalateToRole.Value))
            return AlertServiceResult<AlertDetailResponse>.Validation(nameof(request.EscalateToRole),
                "Legacy roles (Dispatcher, ManagementViewer) cannot be escalated alerts. Use SystemAdministrator, OperationsSupervisor, WarehouseOperator, or DeliveryDriver.");

        var alert = await _db.Alerts
            .Include(a => a.RoleRecipients)
            .FirstOrDefaultAsync(a => a.Id == id, ct);
        if (alert is null) return AlertNotFound(id);

        if (!IsActiveStatus(alert.Status))
        {
            return AlertServiceResult<AlertDetailResponse>.Conflict("Alert is closed",
                $"Alert '{alert.AlertCode}' is {alert.Status} and cannot be escalated.");
        }

        var now = DateTimeOffset.UtcNow;
        var targetRole = request.EscalateToRole ?? UserRole.OperationsSupervisor;

        Guid? escalatedTargetUserId = null;
        if (targetRole == UserRole.DeliveryDriver)
        {
            var resolvedDriver = await ResolveDriverRecipientForAlertAsync(
                alert.AssignedToRole == UserRole.DeliveryDriver ? alert.AssignedToUserId : null,
                alert.TruckId,
                alert.RouteId,
                alert.RouteStopId,
                alert.ParcelId,
                ct);
            if (resolvedDriver is null)
            {
                return AlertServiceResult<AlertDetailResponse>.Validation(
                    nameof(request.EscalateToRole),
                    "Cannot escalate alert to DeliveryDriver because no active driver account could be resolved for this alert.");
            }
            escalatedTargetUserId = resolvedDriver.UserId;
        }

        var ownsTransaction = _db.Database.CurrentTransaction is null;
        await using var transaction = await BeginOwnedTransactionIfRelationalAsync(ct);

        alert.EscalationLevel++;
        alert.LastEscalatedAt = now;
        alert.UpdatedAt = now;

        if (!alert.RoleRecipients.Any(r => r.Role == targetRole))
        {
            _db.AlertRoleRecipients.Add(new AlertRoleRecipient
            {
                Id = Guid.NewGuid(),
                AlertId = alert.Id,
                Role = targetRole,
                AssignedAt = now
            });
        }

        _db.AlertNotifications.Add(new AlertNotification
        {
            Id = Guid.NewGuid(),
            AlertId = alert.Id,
            RecipientRole = targetRole,
            RecipientUserId = escalatedTargetUserId,
            Title = $"Escalated (L{alert.EscalationLevel}): {alert.Title}",
            Message = alert.Message,
            IsRead = false,
            CreatedAt = now
        });

        _db.AlertActivityHistory.Add(new AlertActivityHistory
        {
            Id = Guid.NewGuid(),
            AlertId = alert.Id,
            Action = AlertAction.Escalated,
            FromStatus = alert.Status,
            ToStatus = alert.Status,
            ActorRole = request.ActorRole,
            ActorUserId = request.ActorUserId,
            ActorDisplayName = TrimOrNull(request.ActorDisplayName),
            TargetRole = targetRole,
            TargetUserId = escalatedTargetUserId,
            Notes = TrimOrNull(request.Notes) ?? $"Escalated to level {alert.EscalationLevel}.",
            CreatedAt = now
        });

        await _db.SaveChangesAsync(ct);
        if (transaction is not null)
            await transaction.CommitAsync(ct);

        var detail = (await ProjectDetailAsync(id, ct))!;
        if (ownsTransaction)
        {
            await PublishAlertEventAsync(
                "AlertEscalated",
                detail.Id,
                detail.AlertCode,
                detail.RecipientRoles,
                $"Alert {detail.AlertCode} escalated to level {detail.EscalationLevel}.",
                ct);
        }
        return AlertServiceResult<AlertDetailResponse>.Ok(detail);
    }

    public Task<AlertServiceResult<List<AlertActivityHistoryResponse>>> GetHistoryAsync(
        Guid alertId, CancellationToken ct = default) =>
        GetHistoryAsync(alertId, excludeAdminOnly: false, ct);

    public async Task<AlertServiceResult<List<AlertActivityHistoryResponse>>> GetHistoryAsync(
        Guid alertId, bool excludeAdminOnly, CancellationToken ct = default)
    {
        var alertInfo = await _db.Alerts
            .AsNoTracking()
            .Where(a => a.Id == alertId)
            .Select(a => new
            {
                a.Id,
                Roles = a.RoleRecipients.Select(r => r.Role).ToList()
            })
            .FirstOrDefaultAsync(ct);
        if (alertInfo is null)
            return AlertServiceResult<List<AlertActivityHistoryResponse>>.NotFound(
                "Alert not found", $"No alert exists with id '{alertId}'.");

        if (excludeAdminOnly && IsAdminOnlyRecipients(alertInfo.Roles))
            return AlertServiceResult<List<AlertActivityHistoryResponse>>.Forbidden(
                "Access denied", "Operators cannot access history for SystemAdministrator-only alerts.");

        var history = await _db.AlertActivityHistory
            .AsNoTracking()
            .Where(h => h.AlertId == alertId)
            .OrderByDescending(h => h.CreatedAt)
            .Select(h => new AlertActivityHistoryResponse
            {
                Id = h.Id,
                AlertId = h.AlertId,
                Action = h.Action,
                FromStatus = h.FromStatus,
                ToStatus = h.ToStatus,
                ActorRole = h.ActorRole,
                ActorUserId = h.ActorUserId,
                ActorDisplayName = h.ActorDisplayName,
                TargetRole = h.TargetRole,
                TargetUserId = h.TargetUserId,
                Notes = h.Notes,
                CreatedAt = h.CreatedAt
            })
            .ToListAsync(ct);

        return AlertServiceResult<List<AlertActivityHistoryResponse>>.Ok(history);
    }

    public async Task<PagedResponse<AlertNotificationResponse>> GetNotificationsAsync(
        NotificationQueryParameters query, CancellationToken ct = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var q = _db.AlertNotifications.AsNoTracking().AsQueryable();

        if (query.Role.HasValue) q = q.Where(n => n.RecipientRole == query.Role.Value);
        if (query.UnreadOnly == true) q = q.Where(n => !n.IsRead);

        var totalCount = await q.CountAsync(ct);

        var items = await q
            .OrderByDescending(n => n.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(n => new AlertNotificationResponse
            {
                Id = n.Id,
                AlertId = n.AlertId,
                AlertCode = n.Alert.AlertCode,
                AlertSeverity = n.Alert.Severity,
                AlertStatus = n.Alert.Status,
                RecipientRole = n.RecipientRole,
                RecipientUserId = n.RecipientUserId,
                Title = n.Title,
                Message = n.Message,
                IsRead = n.IsRead,
                CreatedAt = n.CreatedAt,
                ReadAt = n.ReadAt
            })
            .ToListAsync(ct);

        return new PagedResponse<AlertNotificationResponse>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public async Task<UnreadCountResponse> GetUnreadCountAsync(UserRole? role = null, CancellationToken ct = default)
    {
        var q = _db.AlertNotifications.AsNoTracking().Where(n => !n.IsRead);
        if (role.HasValue) q = q.Where(n => n.RecipientRole == role.Value);

        return new UnreadCountResponse
        {
            Role = role,
            UnreadCount = await q.CountAsync(ct)
        };
    }

    public async Task<AlertServiceResult<AlertNotificationResponse>> MarkNotificationReadAsync(
        Guid id, CancellationToken ct = default)
    {
        var notification = await _db.AlertNotifications
            .Include(n => n.Alert)
            .FirstOrDefaultAsync(n => n.Id == id, ct);

        if (notification is null)
        {
            return AlertServiceResult<AlertNotificationResponse>.NotFound(
                "Notification not found", $"No notification exists with id '{id}'.");
        }

        if (!notification.IsRead)
        {
            notification.IsRead = true;
            notification.ReadAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
        }

        return AlertServiceResult<AlertNotificationResponse>.Ok(new AlertNotificationResponse
        {
            Id = notification.Id,
            AlertId = notification.AlertId,
            AlertCode = notification.Alert.AlertCode,
            AlertSeverity = notification.Alert.Severity,
            AlertStatus = notification.Alert.Status,
            RecipientRole = notification.RecipientRole,
            RecipientUserId = notification.RecipientUserId,
            Title = notification.Title,
            Message = notification.Message,
            IsRead = notification.IsRead,
            CreatedAt = notification.CreatedAt,
            ReadAt = notification.ReadAt
        });
    }

    public async Task<MarkAllReadResponse> MarkAllNotificationsReadAsync(
        UserRole? role = null, CancellationToken ct = default)
    {
        var q = _db.AlertNotifications.Where(n => !n.IsRead);
        if (role.HasValue) q = q.Where(n => n.RecipientRole == role.Value);

        var unread = await q.ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;

        foreach (var n in unread)
        {
            n.IsRead = true;
            n.ReadAt = now;
        }

        if (unread.Count > 0)
        {
            await _db.SaveChangesAsync(ct);
        }

        return new MarkAllReadResponse
        {
            Role = role,
            UpdatedCount = unread.Count
        };
    }

    public async Task<PagedResponse<AlertNotificationResponse>> GetNotificationsForUserAsync(
        NotificationAccessScope scope,
        NotificationQueryParameters query,
        CancellationToken ct = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var visible = BuildVisibleNotificationsQuery(scope);
        var readByNotificationId = await _db.AlertNotificationReads
            .AsNoTracking()
            .Where(r => r.UserId == scope.UserId)
            .ToDictionaryAsync(r => r.AlertNotificationId, r => r.ReadAt, ct);

        if (query.UnreadOnly == true)
        {
            var readIds = readByNotificationId.Keys.ToList();
            if (readIds.Count > 0)
                visible = visible.Where(n => !readIds.Contains(n.Id));
        }

        var totalCount = await visible.CountAsync(ct);

        var rawItems = await visible
            .OrderByDescending(n => n.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(n => new
            {
                n.Id,
                n.AlertId,
                n.Alert.AlertCode,
                n.Alert.Severity,
                n.Alert.Status,
                n.RecipientRole,
                n.RecipientUserId,
                n.Title,
                n.Message,
                n.CreatedAt
            })
            .ToListAsync(ct);

        var items = rawItems.Select(n =>
        {
            var hasRead = readByNotificationId.TryGetValue(n.Id, out var readAt);
            return new AlertNotificationResponse
            {
                Id = n.Id,
                AlertId = n.AlertId,
                AlertCode = n.AlertCode,
                AlertSeverity = n.Severity,
                AlertStatus = n.Status,
                RecipientRole = n.RecipientRole,
                RecipientUserId = n.RecipientUserId,
                Title = n.Title,
                Message = n.Message,
                IsRead = hasRead,
                CreatedAt = n.CreatedAt,
                ReadAt = hasRead ? readAt : null
            };
        }).ToList();

        return new PagedResponse<AlertNotificationResponse>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public async Task<UnreadCountResponse> GetUnreadCountForUserAsync(
        NotificationAccessScope scope,
        CancellationToken ct = default)
    {
        var visible = BuildVisibleNotificationsQuery(scope);
        var unreadCount = await visible
            .Where(n => !_db.AlertNotificationReads.Any(r => r.AlertNotificationId == n.Id && r.UserId == scope.UserId))
            .CountAsync(ct);

        return new UnreadCountResponse
        {
            Role = scope.RequestedRole,
            UnreadCount = unreadCount
        };
    }

    public async Task<AlertServiceResult<AlertNotificationResponse>> MarkNotificationReadForUserAsync(
        Guid id,
        NotificationAccessScope scope,
        CancellationToken ct = default)
    {
        var notification = await _db.AlertNotifications
            .AsNoTracking()
            .Include(n => n.Alert)
            .FirstOrDefaultAsync(n => n.Id == id, ct);

        if (notification is null)
        {
            return AlertServiceResult<AlertNotificationResponse>.NotFound(
                "Notification not found", $"No notification exists with id '{id}'.");
        }

        if (!scope.AllowedRoles.Contains(notification.RecipientRole))
        {
            return AlertServiceResult<AlertNotificationResponse>.Forbidden(
                "Access denied", "You do not have permission to access notifications for this role.");
        }

        if (scope.RequireExplicitUserMatch)
        {
            if (!notification.RecipientUserId.HasValue || notification.RecipientUserId.Value != scope.UserId)
            {
                return AlertServiceResult<AlertNotificationResponse>.Forbidden(
                    "Access denied", "You do not have permission to mark this notification as read.");
            }
        }
        else if (notification.RecipientUserId.HasValue && notification.RecipientUserId.Value != scope.UserId)
        {
            return AlertServiceResult<AlertNotificationResponse>.Forbidden(
                "Access denied", "You do not have permission to mark another user's notification as read.");
        }

        var now = DateTimeOffset.UtcNow;

        if (_db.Database.IsNpgsql())
        {
            await _db.Database.ExecuteSqlInterpolatedAsync(
                $@"INSERT INTO alert_notification_reads (""AlertNotificationId"", ""UserId"", ""ReadAt"")
                   VALUES ({notification.Id}, {scope.UserId}, {now})
                   ON CONFLICT (""AlertNotificationId"", ""UserId"") DO NOTHING",
                ct);
        }
        else
        {
            var exists = await _db.AlertNotificationReads
                .AnyAsync(r => r.AlertNotificationId == notification.Id && r.UserId == scope.UserId, ct);
            if (!exists)
            {
                _db.AlertNotificationReads.Add(new AlertNotificationRead
                {
                    AlertNotificationId = notification.Id,
                    UserId = scope.UserId,
                    ReadAt = now
                });
                await _db.SaveChangesAsync(ct);
            }
        }

        var readRecord = await _db.AlertNotificationReads
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.AlertNotificationId == notification.Id && r.UserId == scope.UserId, ct);

        return AlertServiceResult<AlertNotificationResponse>.Ok(new AlertNotificationResponse
        {
            Id = notification.Id,
            AlertId = notification.AlertId,
            AlertCode = notification.Alert.AlertCode,
            AlertSeverity = notification.Alert.Severity,
            AlertStatus = notification.Alert.Status,
            RecipientRole = notification.RecipientRole,
            RecipientUserId = notification.RecipientUserId,
            Title = notification.Title,
            Message = notification.Message,
            IsRead = true,
            CreatedAt = notification.CreatedAt,
            ReadAt = readRecord?.ReadAt ?? now
        });
    }

    public async Task<MarkAllReadResponse> MarkAllNotificationsReadForUserAsync(
        NotificationAccessScope scope,
        CancellationToken ct = default)
    {
        var visible = BuildVisibleNotificationsQuery(scope);
        var unreadIds = await visible
            .Where(n => !_db.AlertNotificationReads.Any(r => r.AlertNotificationId == n.Id && r.UserId == scope.UserId))
            .Select(n => n.Id)
            .ToListAsync(ct);

        if (unreadIds.Count == 0)
        {
            return new MarkAllReadResponse
            {
                Role = scope.RequestedRole,
                UpdatedCount = 0
            };
        }

        var now = DateTimeOffset.UtcNow;

        if (_db.Database.IsNpgsql())
        {
            var inserted = 0;
            foreach (var notificationId in unreadIds)
            {
                inserted += await _db.Database.ExecuteSqlInterpolatedAsync(
                    $@"INSERT INTO alert_notification_reads (""AlertNotificationId"", ""UserId"", ""ReadAt"")
                       VALUES ({notificationId}, {scope.UserId}, {now})
                       ON CONFLICT (""AlertNotificationId"", ""UserId"") DO NOTHING",
                    ct);
            }

            return new MarkAllReadResponse
            {
                Role = scope.RequestedRole,
                UpdatedCount = inserted
            };
        }

        foreach (var notificationId in unreadIds)
        {
            _db.AlertNotificationReads.Add(new AlertNotificationRead
            {
                AlertNotificationId = notificationId,
                UserId = scope.UserId,
                ReadAt = now
            });
        }
        await _db.SaveChangesAsync(ct);

        return new MarkAllReadResponse
        {
            Role = scope.RequestedRole,
            UpdatedCount = unreadIds.Count
        };
    }

    private IQueryable<AlertNotification> BuildVisibleNotificationsQuery(NotificationAccessScope scope)
    {
        var allowed = scope.AllowedRoles.ToList();
        var q = _db.AlertNotifications
            .AsNoTracking()
            .Where(n => allowed.Contains(n.RecipientRole) &&
                        (scope.RequireExplicitUserMatch
                            ? n.RecipientUserId == scope.UserId
                            : (n.RecipientUserId == null || n.RecipientUserId == scope.UserId)));

        if (scope.RequestedRole.HasValue)
            q = q.Where(n => n.RecipientRole == scope.RequestedRole.Value);

        return q;
    }

    private sealed record ResolvedDriverRecipient(Guid UserId, string? DisplayName);

    private async Task<ResolvedDriverRecipient?> ResolveDriverRecipientForAlertAsync(
        Guid? explicitUserId,
        Guid? truckId,
        Guid? routeId,
        Guid? routeStopId,
        Guid? parcelId,
        CancellationToken ct)
    {
        if (explicitUserId.HasValue)
        {
            var explicitDriverUser = await _db.Users
                .AsNoTracking()
                .Include(u => u.Driver)
                .Where(u => u.Id == explicitUserId.Value &&
                            u.IsActive &&
                            u.DriverId != null &&
                            u.Driver != null &&
                            u.Driver.IsActive)
                .Select(u => new ResolvedDriverRecipient(
                    u.Id,
                    u.Driver != null ? u.Driver.FullName : u.Email))
                .FirstOrDefaultAsync(ct);

            return explicitDriverUser;
        }

        var resolvedTruckId = truckId;

        if (!resolvedTruckId.HasValue && routeId.HasValue)
        {
            resolvedTruckId = await _db.Routes
                .AsNoTracking()
                .Where(r => r.Id == routeId.Value)
                .Select(r => (Guid?)r.TruckId)
                .FirstOrDefaultAsync(ct);
        }

        if (!resolvedTruckId.HasValue && routeStopId.HasValue)
        {
            resolvedTruckId = await _db.RouteStops
                .AsNoTracking()
                .Where(s => s.Id == routeStopId.Value)
                .Select(s => (Guid?)s.Route.TruckId)
                .FirstOrDefaultAsync(ct);
        }

        if (!resolvedTruckId.HasValue && parcelId.HasValue)
        {
            var parcelTruckCode = await _db.Parcels
                .AsNoTracking()
                .Where(p => p.Id == parcelId.Value)
                .Select(p => p.TruckId)
                .FirstOrDefaultAsync(ct);

            if (!string.IsNullOrWhiteSpace(parcelTruckCode))
            {
                resolvedTruckId = await _db.Trucks
                    .AsNoTracking()
                    .Where(t => t.TruckCode == parcelTruckCode)
                    .Select(t => (Guid?)t.Id)
                    .FirstOrDefaultAsync(ct);
            }
        }

        if (!resolvedTruckId.HasValue)
            return null;

        var activeDriverId = await _db.DriverAssignments
            .AsNoTracking()
            .Where(a => a.TruckId == resolvedTruckId.Value && a.IsActive)
            .Select(a => (Guid?)a.DriverId)
            .FirstOrDefaultAsync(ct);

        if (!activeDriverId.HasValue)
            return null;

        return await _db.Users
            .AsNoTracking()
            .Include(u => u.Driver)
            .Where(u => u.DriverId == activeDriverId.Value &&
                        u.IsActive &&
                        u.Driver != null &&
                        u.Driver.IsActive)
            .Select(u => new ResolvedDriverRecipient(
                u.Id,
                u.Driver != null ? u.Driver.FullName : u.Email))
            .FirstOrDefaultAsync(ct);
    }

    // ----- helpers -----

    private static bool IsActiveAlertRole(UserRole role) =>
        role is UserRole.SystemAdministrator
            or UserRole.OperationsSupervisor
            or UserRole.WarehouseOperator
            or UserRole.DeliveryDriver;

    private static bool IsAdminOnlyRecipients(IReadOnlyCollection<UserRole> roles) =>
        roles.Count > 0 && roles.All(r => r == UserRole.SystemAdministrator);

    private async Task PublishAlertEventAsync(
        string eventType,
        Guid alertId,
        string alertCode,
        IReadOnlyCollection<UserRole> recipientRoles,
        string message,
        CancellationToken ct)
    {
        if (_notifications is null)
            return;

        var update = new ControlTowerUpdateEvent(
            eventType,
            "Alert",
            alertId,
            message,
            DateTime.UtcNow);

        if (IsAdminOnlyRecipients(recipientRoles))
        {
            await _notifications.PublishToGroupAsync(ControlTowerHub.AdminsGroup, update, ct);
            return;
        }

        await _notifications.PublishAsync(update, ct);
    }

    private static bool IsActiveStatus(AlertStatus status) =>
        status is AlertStatus.New or AlertStatus.Acknowledged or AlertStatus.Assigned or AlertStatus.InProgress;

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? NormalizeDedupeKey(CreateAlertRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.DedupeKey))
            return request.DedupeKey.Trim();

        var entityId = request.ParcelId ?? request.RouteStopId ?? request.RouteId ?? request.TruckId;
        return entityId.HasValue ? $"{request.AlertType}:{entityId.Value:D}" : null;
    }

    private static List<UserRole> GetDefaultRecipientRoles(
        AlertType alertType, AlertCategory category, bool isTechnicalFailure) => alertType switch
    {
        AlertType.IncompleteParcelInformation or
        AlertType.ParcelDimensionDetectionFailed or
        AlertType.ParcelDimensionVerificationRequired =>
        [
            UserRole.WarehouseOperator
        ],
        AlertType.ParcelProcessingFailed => isTechnicalFailure || category == AlertCategory.System
            ? [UserRole.WarehouseOperator, UserRole.SystemAdministrator]
            : [UserRole.WarehouseOperator],
        AlertType.ParcelDeliveryException =>
        [
            UserRole.OperationsSupervisor
        ],
        AlertType.TruckWeightCapacityNearLimit =>
        [
            UserRole.WarehouseOperator,
            UserRole.OperationsSupervisor
        ],
        AlertType.RouteCancelledAfterDispatch or
        AlertType.RouteStopSkipped =>
        [
            UserRole.OperationsSupervisor
        ],
        _ =>
        [
            UserRole.OperationsSupervisor
        ]
    };

    private Task<Guid?> FindActiveAlertIdByDedupeKeyAsync(string dedupeKey, CancellationToken ct) =>
        _db.Alerts
            .AsNoTracking()
            .Where(a => a.DedupeKey == dedupeKey &&
                        (a.Status == AlertStatus.New ||
                         a.Status == AlertStatus.Acknowledged ||
                         a.Status == AlertStatus.Assigned ||
                         a.Status == AlertStatus.InProgress))
            .Select(a => (Guid?)a.Id)
            .FirstOrDefaultAsync(ct);

    private static AlertServiceResult<AlertDetailResponse>? ValidateOptionalRole(UserRole? role, string field)
    {
        if (!role.HasValue || Enum.IsDefined(role.Value)) return null;
        return AlertServiceResult<AlertDetailResponse>.Validation(field, $"{field} is not a recognized role.");
    }

    private static AlertServiceResult<AlertDetailResponse> AlertNotFound(Guid id) =>
        AlertServiceResult<AlertDetailResponse>.NotFound("Alert not found", $"No alert exists with id '{id}'.");

    private Task<AlertDetailResponse?> ProjectDetailAsync(Guid id, CancellationToken ct) =>
        _db.Alerts
            .AsNoTracking()
            .Where(a => a.Id == id)
            .Select(a => new AlertDetailResponse
            {
                Id = a.Id,
                AlertCode = a.AlertCode,
                Category = a.Category,
                AlertType = a.AlertType,
                Severity = a.Severity,
                Status = a.Status,
                Title = a.Title,
                Message = a.Message,
                DedupeKey = a.DedupeKey,
                ParcelId = a.ParcelId,
                ParcelTrackingNumber = a.ParcelTrackingNumberSnapshot,
                TruckId = a.TruckId,
                TruckCode = a.TruckCodeSnapshot,
                RouteId = a.RouteId,
                RouteCode = a.RouteCodeSnapshot,
                RouteStopId = a.RouteStopId,
                RouteStopName = a.RouteStopNameSnapshot,
                AssignedToRole = a.AssignedToRole,
                AssignedToUserId = a.AssignedToUserId,
                AssignedToDisplayName = a.AssignedToDisplayName,
                RecipientRoles = a.RoleRecipients.OrderBy(r => r.Role).Select(r => r.Role).ToList(),
                EscalationLevel = a.EscalationLevel,
                LastEscalatedAt = a.LastEscalatedAt,
                CreatedAt = a.CreatedAt,
                UpdatedAt = a.UpdatedAt,
                CreatedByUserId = a.CreatedByUserId,
                CreatedByRole = a.CreatedByRole,
                AcknowledgedAt = a.AcknowledgedAt,
                AcknowledgedByUserId = a.AcknowledgedByUserId,
                AcknowledgedByRole = a.AcknowledgedByRole,
                StartedAt = a.StartedAt,
                ResolvedAt = a.ResolvedAt,
                ResolvedByUserId = a.ResolvedByUserId,
                ResolvedByRole = a.ResolvedByRole,
                ResolutionNotes = a.ResolutionNotes,
                DismissedAt = a.DismissedAt,
                DismissedByUserId = a.DismissedByUserId,
                DismissedByRole = a.DismissedByRole,
                DismissalReason = a.DismissalReason,
                ActivityHistory = a.ActivityHistory
                    .OrderByDescending(h => h.CreatedAt)
                    .Select(h => new AlertActivityHistoryResponse
                    {
                        Id = h.Id,
                        AlertId = h.AlertId,
                        Action = h.Action,
                        FromStatus = h.FromStatus,
                        ToStatus = h.ToStatus,
                        ActorRole = h.ActorRole,
                        ActorUserId = h.ActorUserId,
                        ActorDisplayName = h.ActorDisplayName,
                        TargetRole = h.TargetRole,
                        TargetUserId = h.TargetUserId,
                        Notes = h.Notes,
                        CreatedAt = h.CreatedAt
                })
                .ToList()
        })
        .FirstOrDefaultAsync(ct);

    private async Task<IDbContextTransaction?> BeginOwnedTransactionIfRelationalAsync(CancellationToken ct)
    {
        if (!_db.Database.IsRelational() || _db.Database.CurrentTransaction is not null)
            return null;

        return await _db.Database.BeginTransactionAsync(ct);
    }

    private static bool IsActiveDedupeUniqueViolation(DbUpdateException ex)
    {
        if (ex.InnerException is not PostgresException pgEx)
            return false;

        if (pgEx.SqlState != PostgresErrorCodes.UniqueViolation)
            return false;

        return string.IsNullOrEmpty(pgEx.ConstraintName)
            || string.Equals(pgEx.ConstraintName, "IX_alerts_DedupeKey_Active", StringComparison.Ordinal);
    }

    private void DetachCreatedAlertEntries(
        Alert alert,
        IEnumerable<AlertRoleRecipient> recipients,
        IEnumerable<AlertNotification> notifications,
        AlertActivityHistory history)
    {
        // Detach dependents before principal so EF Core does not throw on required Restrict relationships.
        _db.Entry(history).State = EntityState.Detached;
        foreach (var notification in notifications)
            _db.Entry(notification).State = EntityState.Detached;
        foreach (var recipient in recipients)
            _db.Entry(recipient).State = EntityState.Detached;
        _db.Entry(alert).State = EntityState.Detached;
    }
}

# Alerts & Operations API (Stage 1 Foundation)

REST API for operational alerts, lifecycle workflow transitions, immutable activity history, and role-targeted notifications in CubeTwin. Built with ASP.NET Core (.NET 10), Entity Framework Core, and PostgreSQL (Supabase).

> CubeTwin is a software-only simulation. Authentication and authorization are deliberately postponed to a later stage; role values in Stage 1 are used for intended recipient routing and development/testing context, not security enforcement.

- **Base URL (development):** `http://localhost:5113`
- **Swagger UI (development only):** `http://localhost:5113/swagger`

---

## Database Entities & Relationships

The additive `AddAlertsAndOperations` migration creates four tables without altering existing `parcels`, `trucks`, `routes`, `route_stops`, or `route_stop_parcels` tables:

| Table | Primary Key | Key Columns & Constraints | Relationships |
|---|---|---|---|
| `alerts` | `Id` (UUID) | `AlertCode` (unique, max 30), `Category`, `AlertType`, `Severity`, `Status`, `Title`, `Message`, `DedupeKey`, snapshot fields (`ParcelTrackingNumberSnapshot`, `TruckCodeSnapshot`, `RouteCodeSnapshot`, `RouteStopNameSnapshot`), lifecycle timestamps/notes, `EscalationLevel`; filtered unique index `IX_alerts_DedupeKey_Active` | Optional nullable FKs (`ParcelId`, `TruckId`, `RouteId`, `RouteStopId`) with `ON DELETE SET NULL` |
| `alert_role_recipients` | `Id` (UUID) | `AlertId`, `Role`, `AssignedAt`; unique `(AlertId, Role)` | `AlertId` → `alerts.Id` (`ON DELETE RESTRICT`) |
| `alert_activity_history` | `Id` (UUID) | `AlertId`, `Action`, `FromStatus`, `ToStatus`, actor/target role & nullable user IDs, `Notes`, `CreatedAt` | `AlertId` → `alerts.Id` (`ON DELETE RESTRICT`) |
| `alert_notifications` | `Id` (UUID) | `AlertId`, `RecipientRole`, nullable `RecipientUserId`, `Title`, `Message`, `IsRead`, `CreatedAt`, `ReadAt` | `AlertId` → `alerts.Id` (`ON DELETE RESTRICT`) |

### Duplicate Prevention (`IX_alerts_DedupeKey_Active`)
- Filtered PostgreSQL unique index on `alerts."DedupeKey"` where `"DedupeKey" IS NOT NULL AND "Status" IN ('New', 'Acknowledged', 'Assigned', 'InProgress')`.
- Duplicate creation requests for an already active issue return the existing active alert (`200 OK`) instead of creating a duplicate.
- Once an alert is `Resolved` or `Dismissed`, a new occurrence with the same `DedupeKey` can be created (`201 Created`).

---

## Enums

- **`AlertCategory`**: `Parcel`, `Truck`, `Route`, `Vision`, `System`
- **`AlertSeverity`**: `Critical`, `High`, `Medium`, `Low`
- **`AlertStatus`**: `New`, `Acknowledged`, `Assigned`, `InProgress`, `Resolved`, `Dismissed`
- **`UserRole`**: `SystemAdministrator`, `OperationsSupervisor`, `Dispatcher`, `WarehouseOperator`, `DeliveryDriver`, `ManagementViewer`
- **`AlertAction`**: `Created`, `Acknowledged`, `Assigned`, `Reassigned`, `Started`, `Resolved`, `Dismissed`, `Escalated`
- **`AlertType`** (stored as text in PostgreSQL):
  - Parcel: `IncompleteParcelInformation`, `ParcelDimensionDetectionFailed`, `ParcelDimensionVerificationRequired`, `ParcelProcessingFailed`, `ParcelDeliveryException`
  - Truck & Route: `TruckWeightCapacityNearLimit`, `RouteCancelledAfterDispatch`, `RouteStopSkipped`

---

## Endpoints

### Alerts

| Method | Endpoint | Success | Errors |
|---|---|---|---|
| GET | `/api/alerts` | `200 OK` paged list (`items`, `page`, `pageSize`, `totalCount`, `totalPages`) | 503 |
| GET | `/api/alerts/summary` | `200 OK` counts by status and active severity (optional `?role=`) | 503 |
| GET | `/api/alerts/{id}` | `200 OK` full alert details with `recipientRoles` and `activityHistory` | 404, 503 |
| POST | `/api/alerts` | `201 Created` (new alert) or `200 OK` (existing active alert matched by `dedupeKey`) | 400, 503 |
| POST | `/api/alerts/{id}/acknowledge` | `200 OK` (`New` → `Acknowledged`) | 400, 404, 409, 503 |
| POST | `/api/alerts/{id}/assign` | `200 OK` (`New` / `Acknowledged` → `Assigned`) | 400, 404, 409, 503 |
| POST | `/api/alerts/{id}/reassign` | `200 OK` (`Assigned` / `InProgress` → reassigned, keeps `InProgress` if started) | 400, 404, 409, 503 |
| POST | `/api/alerts/{id}/start` | `200 OK` (`New` / `Acknowledged` / `Assigned` → `InProgress`) | 400, 404, 409, 503 |
| POST | `/api/alerts/{id}/resolve` | `200 OK` (active → `Resolved`, requires `resolutionNotes`) | 400, 404, 409, 503 |
| POST | `/api/alerts/{id}/dismiss` | `200 OK` (active → `Dismissed`, requires `dismissalReason`) | 400, 404, 409, 503 |
| POST | `/api/alerts/{id}/escalate` | `200 OK` (active → increments `escalationLevel`, records `Escalated` history, notifies target role) | 400, 404, 409, 503 |
| GET | `/api/alerts/{id}/history` | `200 OK` list of `AlertActivityHistory` entries (newest first) | 404, 503 |

Query filters on `GET /api/alerts`: `category`, `alertType`, `severity`, `status`, `recipientRole`, `assignedToRole`, `parcelId`, `truckId`, `routeId`, `activeOnly`, `search`, `page` (default `1`), `pageSize` (default `20`, max `100`).

### Notifications

| Method | Endpoint | Success | Errors |
|---|---|---|---|
| GET | `/api/notifications` | `200 OK` paged notifications (optional `?role=`, `?unreadOnly=`, `?page=`, `?pageSize=`) | 503 |
| GET | `/api/notifications/unread-count` | `200 OK` `{ role, unreadCount }` | 503 |
| POST | `/api/notifications/{id}/read` | `200 OK` updated notification | 404, 503 |
| POST | `/api/notifications/read-all` | `200 OK` `{ role, updatedCount }` (optional `?role=`) | 503 |

---

## Request Examples

### Create an Alert (`POST /api/alerts`)
```json
{
  "category": "Parcel",
  "alertType": "ParcelDeliveryException",
  "severity": "High",
  "title": "Parcel delivery exception reported",
  "message": "Recipient unavailable at delivery address.",
  "parcelId": "3f2b8c1e-7a4d-4e0b-9c55-1d2a6f0b8e11",
  "actorRole": "DeliveryDriver",
  "actorDisplayName": "Driver 01"
}
```

### Assign an Alert (`POST /api/alerts/{id}/assign`)
```json
{
  "assignedToRole": "WarehouseOperator",
  "assignedToDisplayName": "Hub Operator A",
  "actorRole": "OperationsSupervisor",
  "notes": "Verify dimensions at Bay 2."
}
```

### Resolve an Alert (`POST /api/alerts/{id}/resolve`)
```json
{
  "resolutionNotes": "Parcel re-measured and updated in Parcel Management.",
  "actorRole": "WarehouseOperator"
}
```

### Dismiss an Alert (`POST /api/alerts/{id}/dismiss`)
```json
{
  "dismissalReason": "False positive from test scan.",
  "actorRole": "OperationsSupervisor"
}
```

### Escalate an Alert (`POST /api/alerts/{id}/escalate`)
```json
{
  "escalateToRole": "OperationsSupervisor",
  "actorRole": "Dispatcher",
  "notes": "No response after initial assignment."
}
```

---

## Default Recipient-Role Routing

When `recipientRoles` is omitted on `POST /api/alerts`, the service applies targeted defaults (never spamming `ManagementViewer` or all `DeliveryDriver` users):

| Alert Type | Default Recipient Roles |
|---|---|
| `IncompleteParcelInformation` | `WarehouseOperator` |
| `ParcelDimensionDetectionFailed` | `WarehouseOperator` |
| `ParcelDimensionVerificationRequired` | `WarehouseOperator` |
| `ParcelProcessingFailed` | `WarehouseOperator` (adds `SystemAdministrator` when `isTechnicalFailure: true` or `category: "System"`) |
| `ParcelDeliveryException` | `Dispatcher`, `OperationsSupervisor` |
| `TruckWeightCapacityNearLimit` | `WarehouseOperator`, `OperationsSupervisor` |
| `RouteCancelledAfterDispatch` | `Dispatcher`, `OperationsSupervisor` |
| `RouteStopSkipped` | `Dispatcher`, `OperationsSupervisor` |

---

## Automatic Operational Alert Triggers

| Alert Type | Trigger Condition | Status |
|---|---|---|
| `IncompleteParcelInformation` | Automatically raised atomically in `POST/PUT /api/parcels` when a parcel enters `Loading` or `Loaded` without a `TruckId` assigned (deduped by `ParcelId`). Ordinary `400` validation errors and `Received`/`Sorted` drafts never trigger alerts. | Connected |
| `ParcelDeliveryException` | Automatically raised atomically in `POST /api/routes/{routeId}/stops/{stopId}/parcels/{parcelId}/delivery-exception` when a delivery driver reports an unsuccessful delivery (sets parcel `Exception` and notifies `Dispatcher` + `OperationsSupervisor`, deduped per route/stop/parcel). Setting `ParcelStatus.Exception` manually via `PUT /api/parcels/{id}` does **not** trigger an alert. | Connected |
| `ParcelProcessingFailed` | Raised with `isTechnicalFailure: true` on unexpected non-duplicate database failures during parcel create/update (`IAlertService.RaiseParcelProcessingFailedAsync`). Ordinary `400` validation, duplicate tracking numbers, and `409` capacity conflicts never trigger alerts. | Connected |
| `TruckWeightCapacityNearLimit` | Automatically evaluated transactionally on parcel create/update/delete and truck capacity update. Triggers `Medium` at 90%–<95% and upgrades the same active alert to `High` (with `Escalated` history + notification, no duplicate) at ≥95%. Auto-resolves the active alert when utilization drops below 90%. Deduped by `TruckWeightCapacityNearLimit:{truckId}`. | Connected |
| `RouteCancelledAfterDispatch` | Automatically raised (`High`) atomically in `PUT /api/routes/{id}` **only** when a route transitions `InProgress → Cancelled`. Cancelling a `Planned` route does not trigger an alert. Deduped by `RouteCancelledAfterDispatch:{routeId}`. | Connected |
| `RouteStopSkipped` | Automatically raised (`Medium`) atomically in `PUT /api/routes/{routeId}/stops/{stopId}` **only** when a stop on an `InProgress` route transitions to `Skipped`. Skipping a stop on a `Planned` route does not trigger an alert. Deduped by `RouteStopSkipped:{routeId}:{stopId}`. | Connected |
| `ParcelDimensionDetectionFailed` | Service helper `IAlertService.RaiseParcelDimensionDetectionFailedAsync` ready for Conveyor Vision image-based detection failures. | Awaiting Conveyor Vision workflow |
| `ParcelDimensionVerificationRequired` | Service helper `IAlertService.RaiseParcelDimensionVerificationRequiredAsync` ready for Conveyor Vision low-confidence/reviewable detections. | Awaiting Conveyor Vision workflow |

---

## Migration

Review the generated `AddAlertsAndOperations` migration, then apply it when ready:

```powershell
cd backend
dotnet dotnet-ef database update --project CubeTwin.Api
```

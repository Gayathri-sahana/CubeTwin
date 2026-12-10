# Fleet & Routes API

REST API for managing simulated delivery routes, ordered route stops, and parcel-to-stop assignments in CubeTwin. Built with ASP.NET Core (.NET 10), Entity Framework Core, and PostgreSQL (Supabase).

> CubeTwin is a software-only simulation. Routes, stops, and truck assignments are simulated records — no live GPS, telemetry, or external mapping services are used.

- **Base URL (development):** `http://localhost:5113`
- **Swagger UI (development only):** `http://localhost:5113/swagger`

---

## Database Entities & Relationships

The `AddFleetAndRoutes` migration creates three tables while preserving existing `trucks` and `parcels` tables unchanged:

| Table | Primary Key | Key Columns & Constraints | Relationships |
|---|---|---|---|
| `routes` | `Id` (UUID) | `RouteCode` (unique, max 20, upper-case), `RouteName` (max 100), `TruckId` (UUID, indexed), `Status` (string, max 20), `CreatedAt`, `UpdatedAt` | `TruckId` → `trucks.Id` (`ON DELETE RESTRICT`) |
| `route_stops` | `Id` (UUID) | `RouteId` (UUID), `StopName` (max 100), `Destination` (max 200), `Address` (nullable, max 300), `SequenceNumber` (`>= 1`), `Status` (string, max 20), `EstimatedArrival`, `ActualArrival`; unique `(RouteId, SequenceNumber)` | `RouteId` → `routes.Id` (`ON DELETE RESTRICT`) |
| `route_stop_parcels` | `Id` (UUID) | `RouteStopId` (UUID), `ParcelId` (UUID, indexed), `AssignedAt`; unique `(RouteStopId, ParcelId)` | `RouteStopId` → `route_stops.Id` (`ON DELETE RESTRICT`), `ParcelId` → `parcels.Id` (`ON DELETE RESTRICT`) |

- One `Route` belongs to one existing `Truck` and has many `RouteStop` records.
- One `RouteStop` has many `RouteStopParcel` records referencing existing `Parcel` rows.
- All foreign keys use `DeleteBehavior.Restrict` to protect existing `trucks`, `parcels`, and completed route/stop history.

---

## Status Values & Transitions

### Route Status (`RouteStatus`)
- `Planned` — Initial planning state (default when omitted on creation).
- `InProgress` — Route is actively underway.
- `Completed` — Terminal state. All stops must be `Completed` or `Skipped` before completing the route.
- `Cancelled` — Terminal state.

Allowed transitions on `PUT /api/routes/{id}`:
- `Planned` → `InProgress`, `Cancelled`
- `InProgress` → `Completed`, `Cancelled`
- `Completed` and `Cancelled` routes are closed and cannot be modified.

Automatic backend-driven route transitions:
- Adding a stop with status `Arrived` or updating a stop to `Arrived` / `Completed` on a `Planned` route automatically transitions the route to `InProgress`.
- When all stops on a route are `Completed` or `Skipped` **and at least one stop is `Completed`**, the route automatically transitions to `Completed`.
- If all stops are `Skipped` (with zero `Completed` stops), the route is **not** automatically completed.
- When a stop transitions to `Completed`, all parcels assigned to that stop are automatically updated to `Delivered` in the same database transaction.
- A stop containing assigned parcels cannot be marked `Skipped` until its parcels are removed.

### Route Stop Status (`RouteStopStatus`)
- `Pending` — Initial state (default when omitted on creation).
- `Arrived` — Truck has arrived at the stop.
- `Completed` — Terminal state; preserves stop and parcel assignment history.
- `Skipped` — Terminal state.

Allowed transitions on `PUT /api/routes/{routeId}/stops/{stopId}`:
- `Pending` → `Arrived`, `Completed`, `Skipped`
- `Arrived` → `Completed`, `Skipped`
- `Completed` and `Skipped` stops are closed and cannot be modified.

---

## Endpoints

### Routes

| Method | Endpoint | Success | Errors |
|---|---|---|---|
| GET | `/api/routes` | `200 OK` list of route summaries (newest first) | 503 |
| GET | `/api/routes/{id}` | `200 OK` route details with truck, ordered stops, and assigned parcels | 404, 503 |
| POST | `/api/routes` | `201 Created` route details (+ `Location` header) | 400, 409, 503 |
| PUT | `/api/routes/{id}` | `200 OK` updated route details | 400, 404, 409, 503 |
| DELETE | `/api/routes/{id}` | `204 No Content` | 404, 409, 503 |

### Route Stops

| Method | Endpoint | Success | Errors |
|---|---|---|---|
| POST | `/api/routes/{routeId}/stops` | `201 Created` stop response | 400, 404, 409, 503 |
| PUT | `/api/routes/{routeId}/stops/{stopId}` | `200 OK` updated stop response | 400, 404, 409, 503 |
| DELETE | `/api/routes/{routeId}/stops/{stopId}` | `204 No Content` | 404, 409, 503 |

### Parcel Assignment

| Method | Endpoint | Success | Errors |
|---|---|---|---|
| POST | `/api/routes/{routeId}/stops/{stopId}/parcels/{parcelId}` | `201 Created` parcel assignment response | 404, 409, 503 |
| DELETE | `/api/routes/{routeId}/stops/{stopId}/parcels/{parcelId}` | `204 No Content` | 404, 409, 503 |
| POST | `/api/routes/{routeId}/stops/{stopId}/parcels/{parcelId}/delivery-exception` | `201 Created` (or `200 OK` if deduplicated) `AlertDetailResponse` — marks parcel `Exception` and raises `ParcelDeliveryException` alert atomically | 400, 404, 409, 503 |
| POST | `/api/routes/reconcile` | `200 OK` idempotent sync summary (`routesUpdated`, `parcelsUpdated`, `updatedRouteCodes`) | 503 |

---

## Request & Response Examples

### Create a Route (`POST /api/routes`)

Request:
```json
{
  "routeCode": "RT-101",
  "routeName": "Chennai North Morning Run",
  "truckId": "9b1c2f0e-5d3a-4e8b-8a77-0c4f1e2d3b66",
  "status": "Planned"
}
```

Response (`201 Created`):
```json
{
  "id": "e6a41b2c-8f30-4f21-9b1e-22b4f2140a11",
  "routeCode": "RT-101",
  "routeName": "Chennai North Morning Run",
  "truckId": "9b1c2f0e-5d3a-4e8b-8a77-0c4f1e2d3b66",
  "truck": {
    "id": "9b1c2f0e-5d3a-4e8b-8a77-0c4f1e2d3b66",
    "truckCode": "TRK-104",
    "registrationNumber": "TN-01-AB-1234",
    "truckType": "Box Truck",
    "maxWeightCapacity": 3500,
    "status": "Available"
  },
  "status": "Planned",
  "createdAt": "2026-12-04T11:45:00Z",
  "updatedAt": "2026-12-04T11:45:00Z",
  "stopCount": 0,
  "parcelCount": 0,
  "assignedWeight": 0,
  "remainingWeight": 3500,
  "stops": []
}
```

### Add a Stop (`POST /api/routes/{routeId}/stops`)

Request:
```json
{
  "stopName": "Ambattur Hub",
  "destination": "Ambattur Industrial Estate",
  "address": "Plot 14, 2nd Main Road, Ambattur",
  "sequenceNumber": 1,
  "status": "Pending",
  "estimatedArrival": "2026-12-05T09:30:00Z"
}
```

Response (`201 Created`):
```json
{
  "id": "4d8e2c1a-77a2-49e8-91c2-58c2a6b7f301",
  "routeId": "e6a41b2c-8f30-4f21-9b1e-22b4f2140a11",
  "stopName": "Ambattur Hub",
  "destination": "Ambattur Industrial Estate",
  "address": "Plot 14, 2nd Main Road, Ambattur",
  "sequenceNumber": 1,
  "status": "Pending",
  "estimatedArrival": "2026-12-05T09:30:00Z",
  "actualArrival": null,
  "parcelCount": 0,
  "assignedWeight": 0,
  "parcels": []
}
```

### Assign a Parcel to a Stop (`POST /api/routes/{routeId}/stops/{stopId}/parcels/{parcelId}`)

Response (`201 Created`):
```json
{
  "parcelId": "3f2b8c1e-7a4d-4e0b-9c55-1d2a6f0b8e11",
  "trackingNumber": "CT-1011",
  "destination": "Ambattur Industrial Estate",
  "weight": 12.5,
  "deliverySequence": 1,
  "fragile": false,
  "status": "Sorted",
  "assignedAt": "2026-12-04T11:50:00Z"
}
```

---

## Validation Rules & Error Responses

All errors use standard `ProblemDetails` JSON (`400`, `404`, `409`, `503`).

| Rule | HTTP Status | Title / Error |
|---|---|---|
| Missing required fields, invalid length, invalid enum, `SequenceNumber < 1`, or unknown `TruckId` | `400 Bad Request` | Validation error (`errors` dictionary) |
| Unknown route, stop not belonging to route, unknown parcel, or missing parcel assignment | `404 Not Found` | `Route not found`, `Route stop not found`, `Parcel not found`, `Parcel assignment not found` |
| Duplicate `RouteCode` (normalized upper-case) | `409 Conflict` | `Duplicate route code` |
| Truck is in `Maintenance` on an active route | `409 Conflict` | `Truck in maintenance` |
| Truck already assigned to another active (`Planned` or `InProgress`) route | `409 Conflict` | `Truck already assigned to an active route` |
| Route assigned parcel weight exceeds truck `MaxWeightCapacity` | `409 Conflict` | `Truck capacity exceeded` |
| Parcel already assigned to this stop, another stop on this route, or another active route stop | `409 Conflict` | `Parcel already assigned` / `Parcel already assigned to an active stop` |
| Parcel has no truck assignment, belongs to a different truck, or is already `Delivered` | `409 Conflict` | `Parcel truck mismatch` / `Parcel already delivered` |
| Changing a route's truck while stops have assigned parcels | `409 Conflict` | `Route has assigned parcels` |
| Skipping a stop that still has assigned parcels | `409 Conflict` | `Stop has assigned parcels` |
| Completing a route where all stops are `Skipped` (none `Completed`) | `409 Conflict` | `Route has no completed stops` |
| Moving a truck to `Maintenance` while assigned to a `Planned` or `InProgress` route (`PUT /api/trucks/{id}`) | `409 Conflict` | `Truck has active route` |
| Duplicate `SequenceNumber` within the same route | `409 Conflict` | `Duplicate stop sequence number` |
| Invalid route or stop status transition, or modifying a closed route/stop | `409 Conflict` | `Invalid route status transition`, `Invalid stop status transition`, `Route is closed`, `Stop is closed` |
| Completing a route that still has `Pending` or `Arrived` stops | `409 Conflict` | `Route has incomplete stops` |
| Deleting an `InProgress`/`Completed` route, a route with stops, a stop on a non-`Planned` route, an `Arrived`/`Completed` stop, a stop with parcels, or unassigning from a `Completed` stop | `409 Conflict` | `Route cannot be deleted`, `Route has stops`, `Stop cannot be deleted`, `Stop has assigned parcels`, `Stop is completed` |

Example `409 Conflict`:
```json
{
  "title": "Truck already assigned to an active route",
  "status": 409,
  "detail": "Truck 'TRK-104' is already assigned to active route 'RT-101'."
}
```

---

## Migration

Apply the migration against the configured PostgreSQL database:

```powershell
cd backend
dotnet dotnet-ef database update --project CubeTwin.Api
```

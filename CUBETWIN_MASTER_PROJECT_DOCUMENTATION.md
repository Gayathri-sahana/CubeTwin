# CubeTwin / StackSync — Master Technical Handover Documentation

**Document Version:** 1.0  
**Date:** December 4, 2026  
**Repository Root:** `CubeTwin/` (Active branch: `feature/conveyor-vision`)  
**Scope:** Complete codebase, database, API, AI, and team-integration handover for the unified CubeTwin / StackSync logistics intelligence platform.

> **Important Note on Verification:** Every technology, database column, API endpoint, service, and test result in this document is verified directly from the repository source code and observed command outputs. Planned or teammate-owned features (Fleet & Routes, Alerts & Operations, Reports & Analytics, and Route-Based LIFO integration) are explicitly marked as **Proposed / Pending**.

---

## 1. Executive Project Overview

### What CubeTwin / StackSync Is
**CubeTwin** (also branded in the AI Control Tower as **StackSync**) is a software-only smart-hub logistics intelligence platform and digital twin simulation. It models hub parcels, fleet trucks, conveyor-based computer-vision dimensioning, 3D volumetric truck load planning, and real-time AI-assisted operational monitoring.

### The Main Problem It Solves
Logistics hubs must rapidly measure incoming parcels, validate dimensions and weights, pack heterogeneous parcels into finite truck cargo bays without exceeding weight or structural fragility limits, and detect operational bottlenecks (pending measurements, unassigned parcels, overloaded trucks, stale load plans) before dispatch.

### Overall Objective
Provide a unified, database-backed, real-time operational platform where:
1. Incoming parcels are registered manually or via **Conveyor Vision** (AI object detection + depth estimation + OpenCV contour refinement + human verification).
2. Verified parcels are packed into trucks using a deterministic **3D Load Planner** with an interactive Three.js / React Three Fiber 3D twin.
3. Hub operations are continuously monitored by the **AI Control Tower** (deterministic C# rule engine + SignalR real-time updates + optional Google Gemini advisory intelligence).
4. Upcoming teammate modules (**Fleet & Routes**, **Alerts & Operations**, **Reports & Analytics**) integrate cleanly via shared DTOs, APIs, and database contracts.

### How All Modules Work Together
1. **Truck Management (`/trucks`)** & **Parcel Management (`/parcels`)** maintain core fleet and parcel inventory in Supabase PostgreSQL.
2. **Conveyor Vision (`/conveyor-vision`)** ingests parcel images, calls the Python FastAPI vision service (`Grounding DINO` + `Depth Anything V2` + `OpenCV`), stores estimated dimensions, and requires human verification (`VERIFIED` or `MANUAL`) before a parcel becomes eligible for load planning.
3. **3D Load Planner (`/load-planner`)** fetches `VERIFIED` / `MANUAL` parcels and `Available` trucks, computes a deterministic 3D packing layout (`ExtremePointPackingService`) in millimetres/kilograms, persists `Draft` or `Confirmed` `loading_plans`, and assigns placed parcels to the truck (`Status = Loading`).
4. **AI Control Tower (`/control-tower`)** listens to SignalR `"OperationalUpdate"` events emitted after database mutations, runs 7 deterministic C# exception rules (`ControlTowerAnalyzerService`), generates a deterministic operational brief, and optionally enriches insights, per-exception explanations, conversational Q&A, and context-aware recommendations via **Gemini**.

---

## 2. Complete Technology Stack

| Layer | Technology | Verified Version / Details | Source |
| :--- | :--- | :--- | :--- |
| **Frontend Framework** | Next.js (Turbopack) | `16.4.6` | `frontend/cubetwin-web/package.json` |
| **UI Library** | React / React DOM | `19.3.0` | `frontend/cubetwin-web/package.json` |
| **Language (Frontend)** | TypeScript | `^5` (`strict: true`) | `package.json`, `tsconfig.json` |
| **Styling** | Tailwind CSS + `@tailwindcss/turbopack` | `4.3.3` | `package.json`, `next.config.ts` |
| **Icons & Charts** | `lucide-react`, `recharts` | `^1.84.0`, `^3.11.3` | `package.json` |
| **3D Visualization** | `three`, `@react-three/fiber`, `@react-three/drei` | `^0.187.0`, `^9.8.2`, `^10.7.9` | `package.json` |
| **Real-Time Client** | `@microsoft/signalr` | `^11.0.0` | `package.json` |
| **Backend Framework** | ASP.NET Core Web API (.NET) | `net10.0` (C#) | `backend/CubeTwin.Api/CubeTwin.Api.csproj` |
| **Database & Hosting** | PostgreSQL (Supabase) | Managed PostgreSQL via Npgsql | `CubeTwinDbContext.cs`, `Program.cs` |
| **ORM & Migrations** | Entity Framework Core + `Npgsql.EntityFrameworkCore.PostgreSQL` | EF Core Design `10.0.15`, Npgsql `10.0.4` | `CubeTwin.Api.csproj` |
| **Real-Time Server** | ASP.NET Core SignalR | Built-in `net10.0` (`ControlTowerHub`) | `Program.cs`, `Hubs/ControlTowerHub.cs` |
| **API Docs (Dev)** | `Microsoft.AspNetCore.OpenApi` + `Swashbuckle.AspNetCore.SwaggerUI` | `10.0.14` / `11.0.1` | `CubeTwin.Api.csproj`, `Program.cs` |
| **Backend CV / ML** | `OpenCvSharp4` + `Microsoft.ML.OnnxRuntime` | `4.14.0.20261127` / `1.32.0` | `CubeTwin.Api.csproj` |
| **Python Vision Service** | FastAPI + Uvicorn | `fastapi>=0.115.0`, `uvicorn[standard]>=0.32.0` | `vision-service/requirements.txt` |
| **CV / AI Models (Python)** | Hugging Face `transformers`, `timm`, `torch`, `torchvision`, `opencv-python`, `numpy`, `pillow` | `Grounding DINO Tiny` (`IDEA-Research/grounding-dino-tiny`), `Depth Anything V2 Metric Indoor Small` (`depth-anything/Depth-Anything-V2-Metric-Indoor-Small-hf`) | `vision-service/app.py`, `requirements.txt` |
| **Packing Algorithm** | Custom Deterministic 3D Extreme Point + FFD Heuristic | `ExtremePointPackingService` (C#) | `Services/ExtremePointPackingService.cs` |
| **LLM Integration** | Google Gemini REST API (`generateContent`) | `gemini-2.5-flash` (default in `appsettings.json`), `gemini-3.5-flash-lite` (live-verified via User Secrets) | `GeminiControlTowerProvider.cs`, `appsettings.json` |
| **Testing** | xUnit (`2.9.3`), EF Core InMemory (`10.0.5`), Node.js `node:test` | Backend 12 test files; Frontend 3 `.test.mjs` files | `CubeTwin.Api.Tests.csproj`, `lib/**/*.test.mjs` |

---

## 3. System Architecture

```mermaid
flowchart LR
    User["Operator Browser<br/>Next.js 16 (localhost:3000)"]

    subgraph FE["Frontend (cubetwin-web)"]
        UI_CV["Conveyor Vision UI"]
        UI_LP["3D Load Planner<br/>(Three.js / R3F)"]
        UI_CT["AI Control Tower UI<br/>(SignalR + Polling Fallback)"]
        UI_CRUD["Parcels / Trucks / Overview"]
    end

    subgraph BE["ASP.NET Core Backend (localhost:5113)"]
        API["REST Controllers<br/>Parcels, Trucks, ConveyorVision,<br/>LoadPlans, ControlTower, Health"]
        PACK["ExtremePointPackingService<br/>& LoadPlanService"]
        CT_DET["ControlTowerAnalyzerService<br/>Brief & Explanation (Deterministic)"]
        CT_LLM["GeminiControlTowerProvider<br/>Validator + Retry + 30s Cache"]
        HUB["SignalR ControlTowerHub<br/>(/hubs/control-tower)"]
        IMG["LocalImageStorageService<br/>(App_Data/conveyor-vision-images)"]
    end

    subgraph PY["Python Vision Service (127.0.0.1:8001)"]
        FAST["FastAPI (/health, /estimate)"]
        DINO["Grounding DINO Tiny"]
        DEPTH["Depth Anything V2"]
        CV["OpenCV Canny + minAreaRect"]
    end

    DB[("Supabase PostgreSQL<br/>trucks, parcels,<br/>loading_plans, loading_plan_items")]
    GEMINI["Google Gemini REST API<br/>(generativelanguage.googleapis.com)"]

    User --> FE
    UI_CV & UI_LP & UI_CRUD -->|HTTP/JSON + Multipart| API
    UI_CT -->|HTTP/JSON| API
    UI_CT <-->|WebSocket / SignalR<br/>OperationalUpdate| HUB

    API --> PACK
    API --> CT_DET
    API --> IMG
    API -->|POST /estimate| FAST
    FAST --> DINO & DEPTH & CV
    CT_DET -->|Facts-only JSON| CT_LLM
    CT_LLM -->|generateContent| GEMINI
    API & PACK & CT_DET <-->|EF Core + Npgsql| DB
```

### Key Architectural Principles
1. **Deterministic Source of Truth:** All operational facts, exception rules, dimension units, and 3D packing placements are computed by deterministic C# services and persisted in PostgreSQL.
2. **Advisory-Only LLM Layer:** Gemini never queries the database, never mutates state, and every response passes through `ControlTowerLlmValidator` (rejecting unknown IDs, ungrounded numbers, invalid routes, or claims of executed actions).
3. **Standardized Units:** All lengths/widths/heights/positions are stored and exchanged over APIs in **metres (m)**, weights in **kilograms (kg)**, and volumes in **m³** (and `VolumeCm3` on `parcels`). Internally, `ExtremePointPackingService` and Python `vision-service` compute in **millimetres (mm)** and convert at the boundary via `MeasurementUnitConverter`.

---

## 4. Module-by-Module Documentation

### A. Conveyor Vision

#### Purpose & Workflow
Registers incoming parcels either manually or from conveyor-belt photographs, estimates dimensions using AI + computer vision, and enforces human verification before a parcel enters the 3D Load Planner.

```mermaid
flowchart TD
    Start["/conveyor-vision/register"] --> Choice{Registration Method}
    Choice -->|MANUAL| Manual["POST /api/conveyor-vision/parcels/manual<br/>Status: Received, MeasurementStatus: MANUAL"]
    Choice -->|IMAGE| Upload["POST /api/conveyor-vision/parcels/upload<br/>Saved to App_Data/conveyor-vision-images<br/>Status: Received, MeasurementStatus: PENDING"]
    Upload --> Process["POST /api/conveyor-vision/parcels/{id}/process"]
    Process --> Py["Python FastAPI POST /estimate<br/>Grounding DINO + Depth Anything V2 + OpenCV"]
    Py --> Est["Updates L/W/H, ConfidenceScore, DetectionMetadataJson<br/>MeasurementStatus: ESTIMATED"]
    Est --> Verify["/conveyor-vision/verify<br/>Human edits L/W/H (esp. Height) & Weight"]
    Verify -->|PUT /measurements| Draft["Saves Draft (ESTIMATED)"]
    Verify -->|POST /verify| Verified["MeasurementStatus: VERIFIED"]
    Manual --> Ready["Eligible for 3D Load Planner<br/>GET /api/conveyor-vision/load-planner-ready"]
    Verified --> Ready
```

#### AI & Computer Vision Pipeline (`vision-service/app.py`)
1. **Python FastAPI Service (`127.0.0.1:8001`):** Exposes `GET /health` and `POST /estimate`. Uses Hugging Face models on Apple Silicon `mps` (if available) or `cpu`.
2. **Zero-Shot Detection (`IDEA-Research/grounding-dino-tiny`):** Runs prompt `"cardboard shipping box . parcel . package . ruler . credit card ."` with threshold `0.28`. Separates detections into `parcel` vs reference objects (`reference_card` for `"ruler"` / `"credit card"` / `"id card"`).
3. **OpenCV Contour Refinement (`refine_parcel_roi_with_opencv`):** Crops the detected parcel bounding box, converts to grayscale, applies `GaussianBlur(5,5)` + `Canny(50, 150)`, extracts external contours (`RETR_EXTERNAL`), filters contours `>= max(100, w*h*0.08)`, and fits `cv2.minAreaRect` to obtain rotated `long_side` and `short_side` pixel dimensions.
4. **Scale Calibration (`mm_per_pixel`):**
   - *With reference object:* Uses `referenceWidthMm` (or defaults: `reference_card = 85.6 mm`, `ruler = 300.0 mm`, `calibration_marker = 100.0 mm`) divided by the reference box's major pixel axis.
   - *Without reference object:* Falls back to `Depth Anything V2` median parcel depth with `focal_px = 0.85 * max(img_w, img_h)` and emits a verification warning.
5. **Height Estimation (`depth-anything/Depth-Anything-V2-Metric-Indoor-Small-hf`):** Computes `delta_m = surface_depth_m - parcel_depth_m` between the surrounding ring and the inner 50% parcel patch (`0.02 <= delta_m <= 2.5`). Always sets `requiresManualHeight = True` because top-down 2D camera views require human confirmation of parcel height.
6. **ASP.NET Core ↔ Python Communication:** `PythonVisionClient` sends multipart `POST /estimate` (timeout 120s) and converts returned `mm` estimates to `metres` via `MeasurementUnitConverter.MmToMetres`. (Note: `OnnxInferenceService` exists in DI for local YOLOv8n ONNX fallback diagnostics, but `ParcelDetectionService.AnalyzeImageAsync` calls `_pythonVision.EstimateAsync` directly and reports `ModelAvailable = false` if the Python service is offline.)

#### Frontend Pages & Components (`app/conveyor-vision/*`)
- `/conveyor-vision` — KPI dashboard, Python vision availability banner, recent parcels table.
- `/conveyor-vision/register` — Toggle between `MANUAL` form and `IMAGE` upload.
- `/conveyor-vision/process` — Optional reference object type/width calibration, runs `/process`, renders `DetectionOverlay` (SVG bounding boxes over uploaded image).
- `/conveyor-vision/verify` — Manual dimension/weight correction (`Save Draft` vs `Confirm & Verify`).
- `/conveyor-vision/records` — Searchable/filterable table with detail drawer.

---

### B. 3D Load Planner

#### Purpose & Data Sources
Computes collision-free, weight-compliant, fragility-aware 3D loading arrangements inside a truck's cargo bay and renders an interactive 3D digital twin.
- **Trucks:** From `trucks` table (`GET /api/trucks`), requiring positive interior `Length`, `Width`, `Height` (m) and `MaxWeightCapacity` (kg), and `Status != Maintenance` on confirmation.
- **Parcels:** From `GET /api/conveyor-vision/load-planner-ready` (`MeasurementStatus` in `{MANUAL, VERIFIED}` and `L, W, H, Weight > 0`).

#### 3D Visualization Architecture (`components/load-planner/TruckViewport3D.tsx`)
- Built with `@react-three/fiber` (`<Canvas shadows>`) and `@react-three/drei` (`<OrbitControls>`, `<Edges>`), loaded dynamically with `ssr: false`.
- **Coordinate System (1:1 metres):**
  - `X`: Cab Front (`0`) → Rear Loading Door (`truck.Length`)
  - `Y`: Floor (`0`) → Roof (`truck.Height`)
  - `Z`: Left Wall (`0`) → Right Wall (`truck.Width`)
- **Features:** Camera presets (`Full Truck`, `Focus Cargo`, `Rear Door`, `Cab Front`, `Side`, `Top`), color-coding (amber `#f59e0b` for fragile, palette by `deliverySequence`), interactive parcel click selection (`#facc15` highlight), `Labels: On/Off` sprite toggle, and `Loading Step` slider (`1..N`) to replay placement in `loadingSequence` order.

#### Packing Algorithm (`Services/ExtremePointPackingService.cs`)
Implemented as a deterministic **3D Extreme Point + First Fit Decreasing (FFD)** heuristic operating in integer/decimal **millimetres** and **kg**:
1. **Sorting Order:**
   1. `OrderByDescending(p => p.DeliverySequence)` — **Higher `DeliverySequence` is packed first** (deeper toward `X = 0` cab), so lower `DeliverySequence` (`1`, `2`, …) is packed later near the rear door (`X = L`).
   2. `ThenBy(p => p.Fragile)` — Non-fragile before fragile.
   3. `ThenByDescending(p => p.WeightKg)` — Heavier first.
   4. `ThenByDescending(p => VolumeMm3)` — Larger volume first.
   5. `ThenBy(p => p.ParcelId)` — Deterministic tie-breaker.
2. **Candidate Extreme Points:** Starts at `(0, 0, 0)`, ordered by `X` (deepest first), then `Y` (lowest first), then `Z` (left-to-right).
3. **Orientation & Rotation:** Tests upright **0° yaw** `(L, W, H)` and **90° yaw** `(W, L, H)` (if `L != W`). Pitch/roll tipping is disallowed.
4. **Hard Constraints:**
   - **Bounds:** `0 <= X,Y,Z` and `X+ol <= L`, `Y+oh <= H`, `Z+ow <= W`.
   - **Collision:** Strict 3D AABB overlap check against all already-placed parcels.
   - **Weight:** `loadedWeightKg + parcel.WeightKg <= truck.MaxWeightCapacityKg`.
   - **Fragile Handling & Stacking Support (`HasValidSupport`):**
     - Floor placement (`Y <= 0.01 mm`) is always supported.
     - Elevated placement requires **≥ 70%** (`MinSupportRatio = 0.70m`) of the parcel's base area supported by top faces of parcels directly below (`topY` within `0.01 mm`).
     - **Never stacks on top of a fragile parcel** (`if (p.Fragile) return false`), and top-surface extreme points `(X, nextY, Z)` are not generated above fragile parcels.

#### Delivery Sequence Status (Critical Fact)
- Currently, `DeliverySequence` is a **manual integer** (`>= 1`) stored on `parcels`.
- `ExtremePointPackingService` already orders `OrderByDescending(p => p.DeliverySequence)` and searches extreme points from `X = 0` (cab) outward, which naturally produces a **sequence-based LIFO tendency**.
- **However, there is NO route, stop, or destination-order model yet.** `Parcel.Destination` is a free-text string (`max 200`), and there is no route-stop mapping or strict aisle/unloading-blockage validation.

#### Plan Generation & Confirmation (`LoadPlanService.cs`)
- `POST /api/load-plans/generate`: Can run as an unsaved preview (`saveAsDraft: false`, returns `PREVIEW`) or persist a `Draft` (`loading_plans` + `loading_plan_items`), rejecting parcels already in another `Draft`/`Confirmed`/`Dispatched` plan (`409 Conflict`).
- `POST /api/load-plans/{id}/confirm`: Runs in a DB transaction, re-validates truck availability, non-Maintenance status, parcel verification status, capacity, and duplicate-plan conflicts, then sets `plan.Status = Confirmed` and updates **only placed parcels** to `TruckId = truck.TruckCode` and `Status = ParcelStatus.Loading`.

#### Current Limitations
- No route/stop-based LIFO (`Destination` is unlinked text).
- No strict rear-door unloading reachability/corridor check (a low-sequence parcel could theoretically be placed behind a higher-sequence parcel in a parallel Z-lane if an earlier X-slot opened).
- No axle-load / center-of-gravity balancing.
- Confirmed/Dispatched plans cannot be deleted (`409 Conflict`).

---

### C. AI Control Tower (Phases 1–6C)

#### Architecture: Deterministic Engine vs Gemini LLM
- **Deterministic C# Engine (Source of Truth):** `ControlTowerAnalyzerService`, `ControlTowerExplanationService`, and `ControlTowerOperationalBriefService` evaluate live PostgreSQL state and produce all counts, severities, exception IDs, root causes, and briefs.
- **Gemini LLM Layer (Optional Advisory Enhancement):** `GeminiControlTowerProvider` receives only compact, facts-only JSON (`ControlTowerContextBuilder`) and returns structured JSON validated by `ControlTowerLlmValidator`. If disabled, unconfigured, timed out, or rejected by the validator, the backend falls back cleanly to deterministic C# outputs.

#### Deterministic Exception Rules (`ControlTowerAnalyzerService`)
Exception IDs use deterministic keys: `"{RuleCode}:{EntityType}:{EntityId}"`.

| RuleCode | Severity | Category | Trigger Condition |
| :--- | :--- | :--- | :--- |
| `PARCEL_EXCEPTION` | `Critical` | Parcel Operations | `parcel.Status == ParcelStatus.Exception` |
| `MEASUREMENT_PENDING` | `Warning` | Conveyor Vision | `MeasurementStatus` is `PENDING` or `ESTIMATED` and age `> 30 min` (`MeasurementPendingThresholdMinutes`) |
| `UNASSIGNED_PARCEL` | `Warning` | Load Planning | `MeasurementStatus` is `VERIFIED` or `MANUAL`, `TruckId` is null/empty, and age `> 60 min` (`UnassignedParcelThresholdMinutes`) |
| `TRUCK_CAPACITY_RISK` | `Critical` / `Warning` | Fleet & Capacity | `Critical` if `assignedWeight > MaxWeightCapacity`; else `Warning` if parcel or active plan weight/volume `>= 90%` (`TruckHighUtilizationThresholdPct`) |
| `TRUCK_MAINTENANCE_CONFLICT` | `High` | Fleet & Capacity | `truck.Status == Maintenance` and has assigned parcels or `Draft`/`Confirmed` loading plans |
| `UNPLACED_PARCELS` | `High` | Load Planning | `loadingPlan.UnplacedCount > 0` |
| `STALE_LOADING_PLAN` | `Warning` | Load Planning | `loadingPlan.Status` is `Draft` or `Confirmed` and `UpdatedAtUtc` age `> 120 min` (`StaleLoadingPlanThresholdMinutes`) |

#### Real-Time SignalR Integration
- Hub mapped at `/hubs/control-tower` (`ControlTowerHub`). Read-only; exposes no DB operations.
- `IControlTowerNotificationService` (`ControlTowerNotificationService`, singleton) broadcasts `"OperationalUpdate"` (`EventType`, `EntityType`, `EntityId`, `Message`, `OccurredAtUtc`) after successful mutations in `ParcelsController`, `TrucksController`, `LoadPlanService`, and `ParcelRegistrationService`.
- Frontend `useControlTowerRealtime` connects via `@microsoft/signalr` and refreshes overview/exceptions/recommendations on events, falling back to 45s polling (`POLL_INTERVAL_MS = 45_000`) when disconnected.

#### Gemini Integration, Validation, Retry & Caching (Phases 6A–6C)
- **Configuration (`ControlTowerLlmOptions`):** `Enabled` (`false` in `appsettings.json`, `true` in local User Secrets), `Provider` (`"Gemini"`), `Model` (`"gemini-2.5-flash"` default; `"gemini-3.5-flash-lite"` active in User Secrets), `ApiKey` (User Secrets), `TimeoutSeconds` (`10`).
- **API Call:** `POST https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent` with `x-goog-api-key`, `temperature: 0.1`, `responseMimeType: "application/json"`, and strict `responseSchema`.
- **Retry & Cache (`ControlTowerLlmCache`):**
  - Retries up to 2 times (`MaxTransientRetries = 2`) on HTTP `503`, `429` (respects `Retry-After` up to 10s, else exponential backoff + jitter), and `HttpRequestException`. Never retries permanent `4xx` or timeouts.
  - Deduplicates concurrent identical prompts (`InFlightRaw`) and caches `overview`, `explain:{id}`, and `recommendations` for **30 seconds** (`ask` is never cached).
  - Skips `thought: true` response parts and strips markdown code fences.
- **Validation (`ControlTowerLlmValidator`):** Rejects malformed JSON, missing required fields, unknown `ExceptionId` / `EntityId`, mismatched `RuleCode`, invalid routes (not in `/parcels`, `/trucks`, `/load-planner`, `/conveyor-vision`, `/control-tower`, `/`), claims of executed mutations (`"was reassigned"`, `"already confirmed"`, etc.), and numeric tokens absent from `contextJson`. Forces `IsAdvisory = true`.
- **Phase 6C Capabilities:**
  1. **Explain Exception (`POST /api/control-tower/exceptions/{id}/explain`):** Integrated into `ExceptionDetailDrawer.tsx` (`Explain with AI`), separating `ConfirmedFacts` vs `PotentialImpacts`, `Urgency`, `RootCauseAnalysis`, `OperationalImpact`, and `RecommendedResolution`.
  2. **Ask Control Tower AI (`POST /api/control-tower/ask`):** Integrated into `AskControlTowerPanel.tsx`, grounded in `GetOperationalSnapshotAsync()` (`AsNoTracking()`), supporting conversation history, `SupportingFacts`, `UnavailableDataNotes`, and `SuggestedRoutes`.
  3. **Context-Aware Recommendations (`GET /api/control-tower/recommendations`):** Integrated into `ContextRecommendationsPanel.tsx`, separating `UrgentRecommendations` vs `OptimizationSuggestions` with `AffectedEntityIds`, `RelevantExceptionIds`, and module links.

---

### D. Fleet & Routes (Current vs Pending)
- **Currently Implemented:**
  - Full Truck CRUD (`/trucks`, `TrucksController`) with `TruckCode`, `RegistrationNumber`, `TruckType`, dimensions (m), `MaxWeightCapacity` (kg), `Status` (`Available`, `InUse`, `Maintenance`), and live `ParcelCount` / `AssignedWeight` / `RemainingWeight`.
  - `Parcel.TruckId` FK to `trucks.TruckCode` and `Parcel.Destination` (free-text string).
  - Sidebar has a disabled `"Fleet & Routes"` item (`Coming Soon`). Remote Git branch `origin/feature/fleet-and-routes` exists.
- **Pending (Teammate Module):**
  - Route entities, route codes, ordered stops/destinations, driver/trip scheduling, and truck-to-route assignment.
  - Shared contract with 3D Load Planner for Route-Based LIFO (detailed in Section 7).

### E. Alerts & Operations (Current vs Pending)
- **Currently Implemented:**
  - **AI Control Tower** provides real-time operational exception detection (`ControlTowerAnalyzerService`), SignalR `"OperationalUpdate"` broadcasts (`ControlTowerHub`), and `ExceptionDetailDrawer`.
  - Sidebar has a disabled `"Alerts & Operations"` item (`Coming Soon`).
- **Pending (Teammate Module):**
  - Persistent alert history/acknowledgement/resolution workflow (currently exceptions are computed dynamically on each request and not persisted to an `alerts` table), operator assignments, SLA escalation rules, and notification channels (email/SMS/webhook).

### F. Reports & Analytics (Current vs Pending)
- **Currently Implemented:**
  - No `ReportsController` or `AnalyticsController` exists.
  - Sidebar has a disabled `"Reports & Analytics"` item (`Coming Soon`).
  - Overview Dashboard (`/`) combines 4 live KPI cards with **2 hardcoded demo components** (`ParcelTrendsChart.tsx` and `RecentActivityList.tsx`, labeled `"Demo Data"`).
- **Pending:**
  - Historical throughput, utilization trends, exception frequency reports, CSV/PDF export, and replacing the two demo dashboard panels with real aggregated queries over `parcels`, `trucks`, `loading_plans`, and future route/alert tables.

---

## 5. Database Architecture

**Engine:** PostgreSQL (Supabase) via EF Core `Npgsql` (`CubeTwinDbContext.cs`).

### Migrations Implemented (`backend/CubeTwin.Api/Data/Migrations/`)
1. `20261129133407_InitialCreate` — Creates `parcels`.
2. `20261202040634_AddTrucks` — Creates `trucks`, backfills placeholder trucks for legacy `TruckId` values, adds `FK_parcels_trucks_TruckId`.
3. `20261204071756_AddConveyorVisionFieldsToParcels` — Adds 13 Conveyor Vision & audit columns to `parcels`.
4. `20261204111545_AddLoadingPlans` — Creates `loading_plans` and `loading_plan_items`.
5. `20261204121432_StandardizeUnitsToMetres` — Converts `parcels` dimensions to `numeric(10,4)` (metres) and `loading_plan_items` `*Mm` columns to `*M` (`numeric(12,5)`).

### Tables & Relationships

| Table | Primary Key | Key Columns & Types | Foreign Keys / Constraints |
| :--- | :--- | :--- | :--- |
| **`trucks`** | `Id` (`Guid`) | `TruckCode` (varchar 20, **AK**), `RegistrationNumber` (varchar 30, Unique), `TruckType` (varchar 50), `Length`/`Width`/`Height` (`numeric(6,2)`, **m**), `MaxWeightCapacity` (`numeric(10,2)`, **kg**), `Status` (varchar 20) | Check constraints `> 0` on `Length`, `Width`, `Height`, `MaxWeightCapacity`. |
| **`parcels`** | `Id` (`Guid`) | `TrackingNumber` (varchar 50, Unique), `Destination` (varchar 200), `Length`/`Width`/`Height` (`numeric(10,4)`, **m**), `Weight` (`numeric(10,2)`, **kg**), `DeliverySequence` (`int`), `Fragile` (`bool`), `Status` (varchar 20), `TruckId` (varchar 20, nullable), `Name` (150), `Category` (100), `Description` (500), `VolumeCm3` (`numeric(14,2)`), `VolumeM3` (`numeric(12,6)`), `RegistrationMethod` (varchar 20), `MeasurementStatus` (varchar 20), `ImageReference` (500), `SecondaryImageReference` (500), `ConfidenceScore` (`numeric(5,4)`), `DetectionMetadataJson` (`text`), `CreatedAtUtc`, `UpdatedAtUtc` | `FK_parcels_trucks_TruckId` → `trucks.TruckCode` (`DeleteBehavior.Restrict`). |
| **`loading_plans`** | `Id` (`Guid`) | `PlanCode` (varchar 30, Unique), `TruckId` (`Guid`), `Status` (varchar 20), `ParcelCount` (`int`), `UnplacedCount` (`int`), `TotalWeightKg`/`MaxWeightCapacityKg` (`numeric(10,2)`), `UsedVolumeM3`/`TruckVolumeM3` (`numeric(12,6)`), `VolumeUtilizationPct`/`WeightUtilizationPct` (`numeric(5,2)`), `CreatedAtUtc`, `UpdatedAtUtc` | `FK_loading_plans_trucks_TruckId` → `trucks.Id` (`DeleteBehavior.Restrict`). |
| **`loading_plan_items`** | `Id` (`Guid`) | `LoadingPlanId` (`Guid`), `ParcelId` (`Guid`), `LoadingSequence` (`int`), `IsPlaced` (`bool`), `UnplacedReason` (varchar 100), `PositionXM`/`PositionYM`/`PositionZM` (`numeric(12,5)`, **m**), `OrientedLengthM`/`OrientedWidthM`/`OrientedHeightM` (`numeric(12,5)`, **m**), `RotationYawDeg` (`int`) | `LoadingPlanId` → `loading_plans.Id` (`Cascade`); `ParcelId` → `parcels.Id` (`Restrict`); Unique `(LoadingPlanId, ParcelId)`. |

### Enums (Stored as Strings)
- `ParcelStatus`: `Received`, `Sorted`, `Loading`, `Loaded`, `Delivered`, `Exception`
- `TruckStatus`: `Available`, `InUse`, `Maintenance`
- `RegistrationMethod`: `MANUAL`, `IMAGE`
- `MeasurementStatus`: `PENDING`, `ESTIMATED`, `VERIFIED`, `MANUAL`
- `LoadingPlanStatus`: `Draft`, `Confirmed`, `Dispatched`

> **Control Tower Persistence:** None. All exceptions, briefs, AI explanations, Q&A, and recommendations are computed on-demand from `trucks`, `parcels`, `loading_plans`, and `loading_plan_items` (with an in-memory 30-second LLM raw-response cache).

### Shared Tables Warning for Team Integration
`trucks`, `parcels`, and `loading_plans` are shared across modules. **Do not rename, drop, or alter existing columns or enum string values** without team coordination and a backward-compatible EF Core migration.

---

## 6. API Inventory

### Health & Core CRUD
| Method | Route | Purpose | Request DTO | Response DTO | Validation / Service |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `GET` | `/api/health` | API & DB health check | — | `{ api, database }` | `HealthController` (5s DB timeout) |
| `GET` | `/api/parcels` | List parcels (ordered by `DeliverySequence`) | — | `ParcelResponse[]` | `ParcelsController` |
| `GET` | `/api/parcels/{id}` | Get parcel by ID | — | `ParcelResponse` | `404` if missing |
| `POST` | `/api/parcels` | Create parcel | `CreateParcelRequest` | `ParcelResponse` (`201`) | Unique `TrackingNumber`, valid `TruckId` & capacity; SignalR `ParcelCreated` |
| `PUT` | `/api/parcels/{id}` | Update parcel | `UpdateParcelRequest` | `ParcelResponse` | Capacity & uniqueness checks; SignalR `ParcelUpdated`/`ParcelStatusChanged` |
| `DELETE` | `/api/parcels/{id}` | Delete parcel | — | `204 NoContent` | SignalR `ParcelDeleted` |
| `GET` | `/api/trucks` | List trucks with load stats | — | `TruckResponse[]` | `TrucksController` |
| `GET` | `/api/trucks/{id}` | Get truck by ID | — | `TruckResponse` | `404` if missing |
| `POST` | `/api/trucks` | Create truck | `CreateTruckRequest` | `TruckResponse` (`201`) | Unique `TruckCode` & `RegistrationNumber`; SignalR `TruckCreated` |
| `PUT` | `/api/trucks/{id}` | Update truck | `UpdateTruckRequest` | `TruckResponse` | Blocks `TruckCode` change if parcels assigned; `MaxWeightCapacity >= assignedWeight` |
| `DELETE` | `/api/trucks/{id}` | Delete truck | — | `204 NoContent` | Blocked (`409`) if any parcel references `TruckCode` |

### Conveyor Vision (`/api/conveyor-vision`)
| Method | Route | Purpose | Request DTO | Response DTO | Validation / Service |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `GET` | `/api/conveyor-vision/dashboard` | Vision KPIs + Python service health | — | `ConveyorVisionDashboardDto` | `ParcelRegistrationService` |
| `GET` | `/api/conveyor-vision/parcels` | Filterable vision parcel list | Query: `search`, `method`, `status` | `ConveyorVisionParcelResponse[]` | `ParcelRegistrationService` |
| `GET` | `/api/conveyor-vision/parcels/{id}` | Vision parcel detail | — | `ConveyorVisionParcelResponse` | `404` if missing |
| `GET` | `/api/conveyor-vision/load-planner-ready` | Eligible parcels (`MANUAL`/`VERIFIED`, dims & weight > 0) | — | `ParcelResponse[]` | `ParcelRegistrationService` |
| `POST` | `/api/conveyor-vision/parcels/manual` | Register manual parcel | `ManualParcelRegistrationRequest` | `ConveyorVisionParcelResponse` (`201`) | Sets `MANUAL`; SignalR `ParcelCreated` |
| `POST` | `/api/conveyor-vision/parcels/upload` | Upload parcel image (`<=10MB` default, 20MB limit) | `multipart/form-data` | `ConveyorVisionParcelResponse` (`201`) | `.jpg/.jpeg/.png/.webp`; sets `PENDING` |
| `POST` | `/api/conveyor-vision/parcels/{id}/process` | Run Python AI/CV estimation | `ProcessParcelImageRequest?` | `ConveyorVisionParcelResponse` | Calls `PythonVisionClient`; sets `ESTIMATED` |
| `PUT` | `/api/conveyor-vision/parcels/{id}/measurements` | Save corrected dimensions | `UpdateEstimatedDimensionsRequest` | `ConveyorVisionParcelResponse` | Dims `0.0001..1000` m; SignalR `ParcelMeasurementsUpdated` |
| `POST` | `/api/conveyor-vision/parcels/{id}/verify` | Confirm & verify measurements | `VerifyParcelMeasurementsRequest` | `ConveyorVisionParcelResponse` | Requires `ConfirmVerification == true`; sets `VERIFIED` |
| `GET` | `/api/conveyor-vision/parcels/{id}/image` | Stream stored parcel image | — | File stream | `LocalImageStorageService` |

### 3D Load Planner (`/api/load-plans`)
| Method | Route | Purpose | Request DTO | Response DTO | Validation / Service |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `POST` | `/api/load-plans/generate` | Generate preview or save `Draft` | `GenerateLoadPlanRequest` | `LoadPlanResponse` (`200`/`201`) | `LoadPlanService` + `ExtremePointPackingService`; SignalR `LoadingPlanCreated` if saved |
| `GET` | `/api/load-plans` | List loading plans | — | `LoadPlanResponse[]` | Ordered newest first |
| `GET` | `/api/load-plans/{id}` | Get loading plan detail | — | `LoadPlanResponse` | `404` if missing |
| `POST` | `/api/load-plans/{id}/confirm` | Confirm `Draft` & assign placed parcels | — | `LoadPlanResponse` | Transaction; checks truck not `Maintenance`, capacity, conflicts; SignalR `LoadingPlanConfirmed` |
| `DELETE` | `/api/load-plans/{id}` | Delete `Draft` plan | — | `204 NoContent` | Only `Draft` allowed (`409` if `Confirmed`/`Dispatched`) |

### AI Control Tower (`/api/control-tower` & SignalR)
| Method | Route | Purpose | Request DTO | Response DTO | Validation / Service |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `GET` | `/api/control-tower/overview` | Health, counts, brief, optional Gemini insight | — | `ControlTowerOverviewResponse` | `ControlTowerAnalyzerService` + `GeminiControlTowerProvider` |
| `GET` | `/api/control-tower/exceptions` | Filtered active exceptions | Query: `severity`, `category`, `entityType` | `ControlTowerExceptionDto[]` | Ordered by severity, detected time |
| `GET` | `/api/control-tower/exceptions/{id}` | Single exception detail | — | `ControlTowerExceptionDto` | URL-decodes `id`; `404` if missing |
| `POST` | `/api/control-tower/exceptions/{id}/explain` | AI root-cause & impact breakdown | — | `ControlTowerExplainExceptionResponse` | Validated Gemini or deterministic fallback |
| `POST` | `/api/control-tower/ask` | Conversational hub Q&A | `ControlTowerAskRequest` (`question` 2..1000 chars, `history`) | `ControlTowerAskResponse` | Grounded in `GetOperationalSnapshotAsync` |
| `GET` | `/api/control-tower/recommendations` | Urgent actions vs optimization suggestions | — | `ControlTowerRecommendationsResponse` | Validated Gemini or deterministic fallback |
| `WS` | `/hubs/control-tower` | SignalR real-time updates (`OperationalUpdate`) | — | `ControlTowerUpdateEvent` | `ControlTowerHub` (read-only broadcast) |

---

## 7. Critical Upcoming Integration: Route-Based LIFO Loading

### Current State vs LIFO Requirement
1. **How `DeliverySequence` works today:** `Parcel.DeliverySequence` is a standalone integer (`>= 1`). `ExtremePointPackingService` packs `OrderByDescending(p => p.DeliverySequence)` into extreme points sorted by `X` ascending (`X = 0` cab → `X = L` rear door).
2. **Does it already follow LIFO?** Partially by sequence number, **not** by real routes. Because extreme points are sorted `(X, Y, Z)` globally, if a tall `DeliverySequence = 3` parcel leaves a floor gap beside it at `X = 0`, a later `DeliverySequence = 1` parcel could be placed at `X = 0` beside it or behind another lane, and `Parcel.Destination` is never matched against an ordered route.
3. **Required Changes for Route-Based LIFO:**
   - **Map Stop Sequence to Priority:** Given a route with stops `1, 2, ..., K` (Stop 1 visited first, Stop `K` visited last), parcels for **Stop `K`** must receive the highest loading priority (packed first, deepest at `X = 0`), while **Stop 1** receives the lowest loading priority (packed last, closest to the rear door `X = L`).
   - **Group Same-Destination Parcels:** Within the same `StopSequence`, pack non-fragile, heavier, larger-volume parcels first (preserving current stability rules) so parcels for a single stop form cohesive longitudinal zones.
   - **Enforce Unloading Reachability:** Add a corridor/layer validation check (e.g., for every stop `s`, no parcel with `StopSequence > s` may block the `+X` rear-door extraction path of a parcel with `StopSequence == s`, or pack in strict stop-monotonic `X` zones when strict LIFO is enabled).
   - **Preserve All Existing Constraints:** Keep 0°/90° yaw rotation, bay bounds, AABB non-overlap, `MaxWeightCapacity`, `70%` support area, and no stacking on fragile parcels.
   - **3D Visualization:** Color-code or group parcels by `StopSequence` / `DestinationName`, show stop badges (`Stop 1 — Rear Door` → `Stop K — Cab`), and let the `Loading Step` slider highlight unloading order in reverse (`Stop 1` first).

```mermaid
flowchart LR
    FR["Fleet & Routes Module (Teammate)<br/>Predetermined Route + Ordered Stops"] -->|Proposed Contract:<br/>RouteId, Stops[], Parcel->StopId| LP["3D Load Planner<br/>(ExtremePointPackingService)"]
    LP -->|Map StopSequence S -> Priority<br/>Pack Stop K first at X=0 Cab<br/>Pack Stop 1 last at X=L Rear Door| V3D["TruckViewport3D<br/>Stop-colored 3D Twin & Unload Validation"]
```

### Proposed Shared Integration Contract (Not Yet Implemented)
Both developers should agree on an HTTP/service DTO contract before touching `LoadPlanService` or `ExtremePointPackingService`:

```csharp
// PROPOSED INTEGRATION CONTRACT (Not currently in repository)
public sealed record RouteStopDto(
    Guid StopId,
    int StopSequence,          // 1 = first visited (nearest rear door), N = last visited (nearest cab)
    string DestinationCode,
    string DestinationName
);

public sealed record RouteScheduleDto(
    Guid RouteId,
    string RouteCode,
    string RouteName,
    IReadOnlyList<RouteStopDto> Stops
);
```
- `Parcel` / `GenerateLoadPlanRequest` extension (proposed): optional `Guid? RouteId` on `GenerateLoadPlanRequest` and optional `Guid? RouteStopId` (or `DestinationCode` matching `RouteStopDto`) on `Parcel` / `PackingParcelInput`. If `RouteId` is omitted, `LoadPlanService` falls back cleanly to `Parcel.DeliverySequence`.

---

## 8. Cross-Module AI Architecture

| Module | Implemented AI (Today) | Proposed Future AI (Advisory Only) |
| :--- | :--- | :--- |
| **Conveyor Vision** | `Grounding DINO Tiny` (zero-shot box/ref detection) + `Depth Anything V2` (metric depth height estimation) + OpenCV Canny/`minAreaRect` | Multi-angle fusion, automated damage/label OCR flags (with human confirmation preserved) |
| **AI Control Tower** | Deterministic 7-rule analyzer + Gemini (`gemini-3.5-flash-lite` / `gemini-2.5-flash`) for Overview Insights, Explain Exception, Ask AI, and Context Recommendations | Cross-module anomaly correlation once Fleet & Routes and Alerts data are persisted |
| **3D Load Planner** | Deterministic C# `ExtremePointPackingService` (no LLM in packing loop) | Advisory "what-if" truck selection or re-pack suggestions surfaced via Control Tower |
| **Fleet & Routes** | *None* | Route delay risk explanation, capacity-vs-route mismatch warnings via Control Tower |
| **Alerts & Operations** | *None (Control Tower exceptions are live-computed)* | AI alert triage summaries and root-cause clustering over persisted alert history |
| **Reports & Analytics** | *None* | Natural-language executive shift reports grounded in verified SQL/EF Core aggregates |

All future AI features must preserve the core architectural rule: **deterministic C# services and PostgreSQL remain the single source of truth; LLMs only explain, summarize, or suggest.**

---

## 9. Project Directory Structure

```text
CubeTwin/
├── README.md
├── docs/                                # Existing module/API notes
├── vision-service/                      # Python FastAPI CV/AI inference service
│   ├── app.py                           # Grounding DINO + Depth Anything V2 + OpenCV (/health, /estimate)
│   └── requirements.txt
├── backend/
│   ├── dotnet-tools.json                # Local EF Core CLI tool manifest
│   ├── CubeTwin.Api/
│   │   ├── Program.cs                   # DI, CORS, SignalR, OpenAPI, Npgsql DbContext
│   │   ├── appsettings.json             # Non-secret defaults (ConveyorVision, ControlTowerLlm, Cors)
│   │   ├── Controllers/                 # Parcels, Trucks, ConveyorVision, LoadPlans, ControlTower, Health
│   │   ├── Data/
│   │   │   ├── CubeTwinDbContext.cs
│   │   │   └── Migrations/              # 5 EF Core migrations
│   │   ├── DTOs/                        # Request/Response contracts per module
│   │   ├── Hubs/ControlTowerHub.cs      # SignalR hub (/hubs/control-tower)
│   │   ├── Models/                      # Parcel, Truck, LoadingPlan, LoadingPlanItem & Enums
│   │   └── Services/                    # Packing, LoadPlan, Vision, Analyzer, Brief, Gemini, Validator, SignalR
│   └── CubeTwin.Api.Tests/              # 12 xUnit test files (85 tests)
└── frontend/cubetwin-web/
    ├── package.json                     # Next.js 16, React 19, R3F 9, Three 0.187, SignalR 11
    ├── app/                             # Routes: /, /parcels, /trucks, /conveyor-vision/*, /load-planner, /control-tower
    ├── components/                      # Module UIs + layout (Sidebar, Header, AppShell)
    └── lib/
        ├── api/                         # Typed fetch clients + control-tower.test.mjs
        ├── signalr/                     # Hub connection, React hook + connection test
        ├── types/                       # TypeScript DTO interfaces
        └── utils/                       # Unit conversion helpers (m <-> mm) + units.test.mjs
```

**Key Files to Read First:** `backend/CubeTwin.Api/Program.cs`, `Data/CubeTwinDbContext.cs`, `Services/ExtremePointPackingService.cs`, `Services/ControlTowerAnalyzerService.cs`, `Services/GeminiControlTowerProvider.cs`, `frontend/cubetwin-web/components/load-planner/TruckViewport3D.tsx`, and `vision-service/app.py`.

---

## 10. Local Development Setup (macOS)

### Required Ports & Communication
- **Frontend (`cubetwin-web`):** `http://localhost:3000`
- **Backend (`CubeTwin.Api`):** `http://localhost:5113` (Swagger UI: `/swagger`, Health: `/api/health`, SignalR: `/hubs/control-tower`)
- **Python Vision Service (`vision-service`):** `http://127.0.0.1:8001` (`GET /health`, `POST /estimate`)

### 1. Backend Setup & Startup
```bash
cd CubeTwin/backend/CubeTwin.Api
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<YOUR_SUPABASE_POSTGRES_CONNECTION_STRING>"
dotnet user-secrets set "ControlTowerLlm:Enabled" "true"
dotnet user-secrets set "ControlTowerLlm:Provider" "Gemini"
dotnet user-secrets set "ControlTowerLlm:Model" "gemini-3.5-flash-lite"
dotnet user-secrets set "ControlTowerLlm:ApiKey" "<YOUR_GEMINI_API_KEY>"
dotnet user-secrets set "ControlTowerLlm:TimeoutSeconds" "10"

cd ..
dotnet restore
dotnet run --project CubeTwin.Api --launch-profile http
```
*(To apply existing migrations to a fresh Supabase DB: `dotnet tool restore && dotnet dotnet-ef database update --project CubeTwin.Api`.)*

### 2. Python Vision Service Setup & Startup
```bash
cd CubeTwin/vision-service
python3 -m venv .venv
source .venv/bin/activate
pip install -r requirements.txt
uvicorn app:app --host 127.0.0.1 --port 8001
```
*(First startup downloads `IDEA-Research/grounding-dino-tiny` and `depth-anything/Depth-Anything-V2-Metric-Indoor-Small-hf` from Hugging Face.)*

### 3. Frontend Setup & Startup
```bash
cd CubeTwin/frontend/cubetwin-web
npm install
# Optional: export NEXT_PUBLIC_API_BASE_URL=http://localhost:5113 (defaults to http://localhost:5113)
npm run dev
```

---

## 11. Testing and Verification Status

| Check / Scope | Result Observed | Verification Tier |
| :--- | :--- | :--- |
| **Backend Build (`dotnet build`)** | 0 Warnings, 0 Errors | Build-verified |
| **Backend Tests (`dotnet test`)** | **85 passed, 0 failed, 0 skipped** across 12 xUnit test files | Unit-tested |
| **Frontend Tests (`node --test`)** | **5 passed, 0 failed, 0 skipped** (`units`, `control-tower-connection`, `control-tower` API) | Unit-tested |
| **TypeScript (`npx tsc --noEmit`)** | Passed (0 errors) | Build-verified |
| **ESLint (`npm run lint`)** | Passed (0 errors, 0 warnings) | Build-verified |
| **Next.js Build (`npm run build`)** | Succeeded (13 routes generated) | Build-verified |
| **Phase 6C Live APIs (`localhost:5113`)** | `GET /exceptions` (200, count=2), `POST /exceptions/{id}/explain` (200, `Gemini`), `POST /ask` (200), `GET /recommendations` (200) | Live API-verified |
| **Fleet & Routes / Alerts & Ops / Reports** | Disabled sidebar placeholders only; no backend controllers or DB tables | Planned (Not implemented) |

---

## 12. Git and Team Integration Strategy

### Current Git State (Read-Only Observation)
- **Active Branch:** `feature/conveyor-vision`
- **Other Branches:** `main`, `remotes/origin/feature/conveyor-vision`, `remotes/origin/feature/fleet-and-routes`, `remotes/origin/main`
- **Working Tree:** Contains uncommitted modifications (`Program.cs`, `LoadPlanService.cs`, `ParcelRegistrationService.cs`, `ParcelsController.cs`, `TrucksController.cs`, `appsettings.json`, `package.json`, `Sidebar.tsx`, `app/page.tsx`, `app/load-planner/page.tsx`, etc.) and untracked Phase 1–6C Control Tower backend/frontend/test files.

### High-Conflict Files & Integration Rules
1. **Merge Conflict Hotspots:** `Program.cs`, `CubeTwinDbContext.cs`, `Sidebar.tsx`, `app/page.tsx`, `LoadPlanService.cs`, `appsettings.json`, `package.json`.
2. **Database & Migration Safety:** Never edit already-applied migration files. Teammates adding new tables (`routes`, `route_stops`, `alerts`, etc.) must pull the latest `CubeTwinDbContext` snapshot first and generate **additive migrations** only, using `DeleteBehavior.Restrict` when referencing `trucks` or `parcels`.
3. **Recommended Workflow:**
   1. Commit and merge `feature/conveyor-vision` (including Conveyor Vision, 3D Load Planner, and AI Control Tower Phases 1–6C) cleanly into `main` via PR after team review.
   2. Rebase `feature/fleet-and-routes` onto `main` before adding Fleet & Routes endpoints/entities.
   3. Agree on the shared `RouteScheduleDto` / `RouteStopDto` contract before modifying `ExtremePointPackingService`.
   4. Build `Alerts & Operations` and `Reports & Analytics` on separate feature branches, publishing to `IControlTowerNotificationService` for new operational mutations.

---

## 13. Current Limitations

1. **No Route-Based LIFO Yet:** `ExtremePointPackingService` uses manual `DeliverySequence` only; no route/stop entity or strict rear-door unloading corridor check exists.
2. **2D Camera Height Uncertainty:** Top-down/single-view photos set `requiresManualHeight = true`, requiring human verification in `/conveyor-vision/verify`.
3. **Overview Dashboard Bottom Panels:** `ParcelTrendsChart` and `RecentActivityList` on `/` still use hardcoded demo data.
4. **No Persistent Alerts History:** Control Tower exceptions are computed dynamically on-demand; acknowledgement/assignment/resolution history is not persisted.
5. **No Auth / RBAC Enforced:** `[UseAuthorization]` is registered in `Program.cs`, but controllers have no `[Authorize]` / user identity enforcement yet.
6. **Local Disk Image Storage:** Uploaded parcel images are stored locally in `App_Data/conveyor-vision-images` rather than cloud object storage.

---

## 14. Recommended Development Roadmap

1. **Stabilize & Merge Baseline:** Commit and PR `feature/conveyor-vision` → `main` with all 85 backend tests and frontend checks green.
2. **Integrate Fleet & Routes:** Add `routes` and `route_stops` tables/APIs on `feature/fleet-and-routes`, assign trucks to routes, and expose `RouteScheduleDto`.
3. **Upgrade 3D Load Planner to Route-Based LIFO:** Map `StopSequence` to loading priority, add unloading-corridor validation, and update `TruckViewport3D` stop coloring/inspection.
4. **Implement Alerts & Operations:** Persist alert lifecycle (`Open`, `Acknowledged`, `Resolved`) alongside Control Tower SignalR notifications.
5. **Implement Reports & Analytics:** Replace `/` demo panels with live SQL-aggregated metrics and add `/reports` export views.
6. **Expand Cross-Module AI & Security:** Feed Route + Alert context into `ControlTowerContextBuilder` and add authentication/role guards before production deployment.

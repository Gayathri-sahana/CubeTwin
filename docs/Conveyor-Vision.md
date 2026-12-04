# Conveyor Vision Module

Software-only parcel registration, optional AI-assisted dimensioning, and measurement verification module integrated into CubeTwin / StackSync.

## Architecture Overview

- **Database:** Extends the existing `parcels` table in Supabase PostgreSQL via EF Core migration `AddConveyorVisionFieldsToParcels` (no duplicate parcel table).
- **Storage:** `IImageStorageService` (`LocalImageStorageService`) saves uploaded parcel photographs (`.jpg`, `.jpeg`, `.png`, `.webp`, max 10 MB) on disk using GUID filenames; PostgreSQL stores only `ImageReference`.
- **Computer Vision Pipeline:**
  - `ImageProcessingService`: OpenCV (`OpenCvSharp4`) image decoding, contour/minimum-area-rectangle extraction, and RGB NCHW `[1, 3, 640, 640]` tensor preparation.
  - `OnnxInferenceService`: `Microsoft.ML.OnnxRuntime` YOLO ONNX model loader and NMS post-processing. When model weights are absent, `IsModelAvailable` is `false` and no synthetic detections are fabricated.
  - `ScaleCalibrationService`: Computes `mmPerPixel` from a detected reference object (`reference_card` = 85.6 mm, `ruler` = 300 mm, `calibration_marker` = 100 mm) or user-provided `ReferenceWidthMm`. Single 2D views estimate `lengthMm` and `widthMm` only (`RequiresManualHeight = true`).
  - `ParcelDetectionService`: Orchestrates preprocessing, inference, and calibration.
  - `ParcelDimensionService`: Calculates `VolumeCm3` and `VolumeM3`, and enforces Load Planner eligibility (`MeasurementStatus` = `MANUAL` or `VERIFIED`).
  - `ParcelRegistrationService`: Manages manual registration, image drafts, processing, measurement updates, verification, and dashboard metrics.

## Configuration & Environment Variables

| Setting | Env Var | Default | Purpose |
|---|---|---|---|
| `ConnectionStrings:DefaultConnection` | `ConnectionStrings__DefaultConnection` | `""` | Shared Supabase PostgreSQL connection string |
| `ConveyorVision:StoragePath` | `ConveyorVision__StoragePath` | `App_Data/conveyor-vision-images` | Local directory for uploaded parcel images |
| `ConveyorVision:MaxUploadBytes` | `ConveyorVision__MaxUploadBytes` | `10485760` (10 MB) | Maximum upload file size |
| `ConveyorVision:ModelPath` | `ConveyorVision__ModelPath` | `Models/yolov8n-parcel.onnx` | Path to YOLO ONNX model weights |
| `ConveyorVision:ConfidenceThreshold` | `ConveyorVision__ConfidenceThreshold` | `0.35` | Minimum detection confidence |
| `ConveyorVision:IouThreshold` | `ConveyorVision__IouThreshold` | `0.45` | NMS IoU threshold |

## Required ONNX Model

Place a YOLOv8 ONNX model exported for classes `["parcel", "reference_card", "ruler", "calibration_marker"]` at `CubeTwin/backend/CubeTwin.Api/Models/yolov8n-parcel.onnx` (or update `ConveyorVision:ModelPath`).

## API Endpoints (`/api/conveyor-vision`)

- `GET /api/conveyor-vision/dashboard` — KPI counts, ONNX model status, recent parcels
- `GET /api/conveyor-vision/parcels` — Filterable parcel list (`search`, `method`, `status`)
- `GET /api/conveyor-vision/parcels/{id}` — Parcel details + detection metadata
- `GET /api/conveyor-vision/load-planner-ready` — Verified/manual parcels in `mm` / `kg` for 3D Load Planner
- `POST /api/conveyor-vision/parcels/manual` — Manual parcel registration (`MANUAL`)
- `POST /api/conveyor-vision/parcels/upload` — Multipart image upload (`IMAGE`, `PENDING`)
- `POST /api/conveyor-vision/parcels/{id}/process` — Run OpenCV + ONNX + scale calibration
- `PUT /api/conveyor-vision/parcels/{id}/measurements` — Edit estimated measurements
- `POST /api/conveyor-vision/parcels/{id}/verify` — Explicit user confirmation (`VERIFIED`)
- `GET /api/conveyor-vision/parcels/{id}/image` — Serve uploaded parcel image

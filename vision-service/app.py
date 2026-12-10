import asyncio
import hmac
import io
import logging
import os
import threading
from typing import Optional

import cv2
import numpy as np
import torch
from fastapi import FastAPI, File, Form, Header, HTTPException, UploadFile
from PIL import Image, UnidentifiedImageError
from pydantic import BaseModel
from transformers import (
    AutoImageProcessor,
    AutoModelForDepthEstimation,
    AutoModelForZeroShotObjectDetection,
    AutoProcessor,
)

logging.basicConfig(level=logging.INFO)
logger = logging.getLogger("cubetwin-vision")

DETECTOR_MODEL_ID = os.getenv("PARCEL_DETECTOR_MODEL", "IDEA-Research/grounding-dino-tiny")
DEPTH_MODEL_ID = os.getenv(
    "DEPTH_MODEL",
    "depth-anything/Depth-Anything-V2-Metric-Indoor-Small-hf",
)
DETECTION_THRESHOLD = float(os.getenv("DETECTION_THRESHOLD", "0.28"))
VISION_DEVICE = os.getenv("VISION_DEVICE", "auto").strip().lower()
MAX_UPLOAD_BYTES = int(os.getenv("MAX_UPLOAD_BYTES", str(10 * 1024 * 1024)))
MAX_CONCURRENT_INFERENCES = max(1, int(os.getenv("MAX_CONCURRENT_INFERENCES", "2")))
VISION_API_KEY = os.getenv("VISION_API_KEY", "").strip()

ALLOWED_IMAGE_FORMATS = {"JPEG", "PNG", "WEBP"}

REFERENCE_WIDTHS_MM = {
    "reference_card": 85.6,
    "credit card": 85.6,
    "id card": 85.6,
    "ruler": 300.0,
    "calibration_marker": 100.0,
}

app = FastAPI(title="CubeTwin Conveyor Vision Inference Service", version="1.0.0")
_inference_semaphore = asyncio.Semaphore(MAX_CONCURRENT_INFERENCES)


class BoundingBoxOut(BaseModel):
    label: str
    confidence: float
    x: float
    y: float
    width: float
    height: float
    isReferenceObject: bool


class EstimationResponse(BaseModel):
    modelAvailable: bool
    modelUsed: str
    statusMessage: str
    warnings: list[str]
    imageWidthPx: int
    imageHeightPx: int
    parcelBox: Optional[BoundingBoxOut] = None
    referenceBox: Optional[BoundingBoxOut] = None
    detections: list[BoundingBoxOut] = []
    mmPerPixel: Optional[float] = None
    estimatedLengthMm: Optional[float] = None
    estimatedWidthMm: Optional[float] = None
    estimatedHeightMm: Optional[float] = None
    requiresManualHeight: bool = True
    confidenceScore: Optional[float] = None
    perspectiveCorrected: bool = False


def resolve_inference_device(requested: str = VISION_DEVICE) -> str:
    """Resolve target PyTorch device. Production containers set VISION_DEVICE=cpu."""
    if requested == "cpu":
        return "cpu"
    if requested == "mps" and torch.backends.mps.is_available():
        return "mps"
    if requested == "auto" and torch.backends.mps.is_available():
        return "mps"
    return "cpu"


class ModelRegistry:
    def __init__(self, device: Optional[str] = None) -> None:
        self.device = device or resolve_inference_device()
        self._lock = threading.Lock()
        self._det_processor = None
        self._det_model = None
        self._depth_processor = None
        self._depth_model = None
        self._load_error: Optional[str] = None

    def ensure_loaded(self) -> None:
        if self._det_model is not None and self._depth_model is not None:
            return
        with self._lock:
            if self._det_model is not None and self._depth_model is not None:
                return
            try:
                logger.info("Loading detector %s on %s", DETECTOR_MODEL_ID, self.device)
                self._det_processor = AutoProcessor.from_pretrained(DETECTOR_MODEL_ID)
                self._det_model = AutoModelForZeroShotObjectDetection.from_pretrained(
                    DETECTOR_MODEL_ID
                ).to(self.device)
                self._det_model.eval()

                logger.info("Loading depth estimator %s on %s", DEPTH_MODEL_ID, self.device)
                self._depth_processor = AutoImageProcessor.from_pretrained(DEPTH_MODEL_ID)
                self._depth_model = AutoModelForDepthEstimation.from_pretrained(
                    DEPTH_MODEL_ID
                ).to(self.device)
                self._depth_model.eval()
                self._load_error = None
            except Exception as exc:
                self._load_error = str(exc)
                logger.exception("Failed to load pretrained vision models")
                raise

    @property
    def is_loaded(self) -> bool:
        return self._det_model is not None and self._depth_model is not None

    @property
    def load_error(self) -> Optional[str]:
        return self._load_error

    def detect_objects(self, pil_img: Image.Image) -> list[BoundingBoxOut]:
        assert self._det_processor is not None and self._det_model is not None
        prompt = "cardboard shipping box . parcel . package . ruler . credit card ."
        inputs = self._det_processor(images=pil_img, text=prompt, return_tensors="pt").to(
            self.device
        )
        with torch.inference_mode():
            outputs = self._det_model(**inputs)

        results = self._det_processor.post_process_grounded_object_detection(
            outputs,
            inputs.input_ids,
            threshold=DETECTION_THRESHOLD,
            text_threshold=DETECTION_THRESHOLD,
            target_sizes=[pil_img.size[::-1]],
        )[0]

        boxes: list[BoundingBoxOut] = []
        for score, label, box in zip(
            results["scores"], results["labels"], results["boxes"]
        ):
            x1, y1, x2, y2 = [float(v) for v in box.tolist()]
            clean_label = str(label).strip().lower()
            is_ref = any(k in clean_label for k in ("ruler", "credit card", "id card"))
            norm_label = (
                "ruler"
                if "ruler" in clean_label
                else "reference_card"
                if ("credit card" in clean_label or "id card" in clean_label)
                else "parcel"
            )
            boxes.append(
                BoundingBoxOut(
                    label=norm_label,
                    confidence=round(float(score), 4),
                    x=max(0.0, x1),
                    y=max(0.0, y1),
                    width=max(1.0, x2 - x1),
                    height=max(1.0, y2 - y1),
                    isReferenceObject=is_ref,
                )
            )
        return boxes

    def estimate_depth_map(self, pil_img: Image.Image) -> np.ndarray:
        assert self._depth_processor is not None and self._depth_model is not None
        inputs = self._depth_processor(images=pil_img, return_tensors="pt").to(self.device)
        with torch.inference_mode():
            outputs = self._depth_model(**inputs)
            predicted_depth = outputs.predicted_depth
            prediction = torch.nn.functional.interpolate(
                predicted_depth.unsqueeze(1),
                size=pil_img.size[::-1],
                mode="bicubic",
                align_corners=False,
            ).squeeze()
        return prediction.detach().cpu().numpy().astype(np.float32)


registry = ModelRegistry()


def refine_parcel_roi_with_opencv(
    cv_img: np.ndarray, box: BoundingBoxOut
) -> tuple[bool, Optional[float], Optional[float]]:
    img_h, img_w = cv_img.shape[:2]
    x1 = max(0, int(box.x))
    y1 = max(0, int(box.y))
    x2 = min(img_w, int(box.x + box.width))
    y2 = min(img_h, int(box.y + box.height))
    w = x2 - x1
    h = y2 - y1
    if w < 8 or h < 8:
        return False, None, None

    roi = cv_img[y1:y2, x1:x2]
    gray = cv2.cvtColor(roi, cv2.COLOR_BGR2GRAY)
    blurred = cv2.GaussianBlur(gray, (5, 5), 0)
    edges = cv2.Canny(blurred, 50, 150)
    contours, _ = cv2.findContours(edges, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)

    min_area = max(100.0, w * h * 0.08)
    valid = [c for c in contours if cv2.contourArea(c) >= min_area]
    if not valid:
        return False, None, None

    largest = max(valid, key=cv2.contourArea)
    rect = cv2.minAreaRect(largest)
    rw, rh = rect[1]
    if rw <= 0 or rh <= 0:
        return False, None, None

    long_side = max(rw, rh)
    short_side = min(rw, rh)
    angle = abs(float(rect[2]))
    perspective_corrected = 1.0 < angle < 89.0
    return perspective_corrected, float(long_side), float(short_side)


def estimate_height_from_depth(
    depth_map: np.ndarray, box: BoundingBoxOut
) -> tuple[Optional[float], list[str]]:
    img_h, img_w = depth_map.shape[:2]
    x1 = max(0, int(box.x))
    y1 = max(0, int(box.y))
    x2 = min(img_w, int(box.x + box.width))
    y2 = min(img_h, int(box.y + box.height))
    if x2 - x1 < 8 or y2 - y1 < 8:
        return None, ["Parcel region too small for depth-based height estimation."]

    # Top surface depth from inner 50% of parcel box
    inset_x = max(1, (x2 - x1) // 4)
    inset_y = max(1, (y2 - y1) // 4)
    parcel_patch = depth_map[y1 + inset_y : y2 - inset_y, x1 + inset_x : x2 - inset_x]
    if parcel_patch.size == 0:
        parcel_patch = depth_map[y1:y2, x1:x2]

    # Surrounding conveyor/surface ring just outside the parcel box
    pad = max(12, int(min(box.width, box.height) * 0.15))
    ox1 = max(0, x1 - pad)
    oy1 = max(0, y1 - pad)
    ox2 = min(img_w, x2 + pad)
    oy2 = min(img_h, y2 + pad)

    ring_mask = np.ones((oy2 - oy1, ox2 - ox1), dtype=bool)
    ring_mask[(y1 - oy1) : (y2 - oy1), (x1 - ox1) : (x2 - ox1)] = False
    outer_patch = depth_map[oy1:oy2, ox1:ox2]
    ring_values = outer_patch[ring_mask]

    if ring_values.size < 20:
        return None, ["Insufficient surrounding surface area to estimate height from depth."]

    surface_depth_m = float(np.median(ring_values))
    parcel_depth_m = float(np.percentile(parcel_patch, 25))
    delta_m = surface_depth_m - parcel_depth_m

    # Realistic parcel height range: 20 mm to 2500 mm
    if delta_m < 0.02 or delta_m > 2.5:
        return None, [
            "Height could not be reliably determined from this single camera angle. Please enter height manually or upload a side view."
        ]

    return round(delta_m * 1000.0, 1), []


def _validate_and_decode_image(raw_bytes: bytes) -> Image.Image:
    if not raw_bytes:
        raise HTTPException(status_code=400, detail="Empty image upload.")
    if len(raw_bytes) > MAX_UPLOAD_BYTES:
        raise HTTPException(
            status_code=413,
            detail=f"Image exceeds maximum allowed size of {MAX_UPLOAD_BYTES} bytes.",
        )

    try:
        with Image.open(io.BytesIO(raw_bytes)) as probe:
            img_format = (probe.format or "").upper()
            if img_format not in ALLOWED_IMAGE_FORMATS:
                raise HTTPException(
                    status_code=400,
                    detail="Unsupported image format. Allowed formats: JPEG, PNG, WEBP.",
                )
            probe.verify()

        with Image.open(io.BytesIO(raw_bytes)) as img:
            return img.convert("RGB")
    except HTTPException:
        raise
    except (UnidentifiedImageError, OSError, ValueError) as exc:
        raise HTTPException(status_code=400, detail=f"Invalid or corrupted image file: {exc}") from exc


def _validate_reference_params(
    reference_object_type: Optional[str], reference_width_mm: Optional[float]
) -> Optional[str]:
    normalized_type: Optional[str] = None
    if reference_object_type is not None and reference_object_type.strip():
        candidate = reference_object_type.strip().lower()
        if candidate not in REFERENCE_WIDTHS_MM:
            raise HTTPException(
                status_code=400,
                detail="Unsupported referenceObjectType. Allowed values: reference_card, credit card, id card, ruler, calibration_marker.",
            )
        normalized_type = (
            "reference_card"
            if candidate in ("credit card", "id card")
            else candidate
        )

    if reference_width_mm is not None and (
        not np.isfinite(reference_width_mm) or reference_width_mm <= 0 or reference_width_mm > 5000
    ):
        raise HTTPException(
            status_code=400,
            detail="referenceWidthMm must be between 0 and 5000 mm.",
        )

    return normalized_type


def _run_inference_sync(pil_img: Image.Image) -> tuple[list[BoundingBoxOut], np.ndarray]:
    registry.ensure_loaded()
    detections = registry.detect_objects(pil_img)
    depth_map = registry.estimate_depth_map(pil_img)
    return detections, depth_map


@app.get("/health")
def health():
    return {
        "status": "ok",
        "device": registry.device,
        "modelsLoaded": registry.is_loaded,
        "detectorModel": DETECTOR_MODEL_ID,
        "depthModel": DEPTH_MODEL_ID,
        "loadError": registry.load_error,
    }


@app.post("/estimate", response_model=EstimationResponse)
async def estimate(
    file: UploadFile = File(...),
    referenceObjectType: Optional[str] = Form(None),
    referenceWidthMm: Optional[float] = Form(None),
    x_vision_api_key: Optional[str] = Header(default=None, alias="X-Vision-Api-Key"),
):
    if VISION_API_KEY and not hmac.compare_digest(x_vision_api_key or "", VISION_API_KEY):
        raise HTTPException(status_code=401, detail="Invalid or missing vision API key.")

    normalized_ref_type = _validate_reference_params(referenceObjectType, referenceWidthMm)
    raw_bytes = await file.read(MAX_UPLOAD_BYTES + 1)
    pil_img = _validate_and_decode_image(raw_bytes)

    cv_img = cv2.cvtColor(np.array(pil_img), cv2.COLOR_RGB2BGR)
    img_w, img_h = pil_img.size

    try:
        async with _inference_semaphore:
            detections, depth_map = await asyncio.to_thread(_run_inference_sync, pil_img)
    except Exception as exc:
        logger.warning("Vision inference failed: %s", type(exc).__name__)
        return EstimationResponse(
            modelAvailable=False,
            modelUsed=f"{DETECTOR_MODEL_ID} + {DEPTH_MODEL_ID}",
            statusMessage=f"Pretrained models could not complete inference: {exc}",
            warnings=["AI inference models unavailable; please enter measurements manually."],
            imageWidthPx=img_w,
            imageHeightPx=img_h,
            requiresManualHeight=True,
        )

    parcel_boxes = [d for d in detections if not d.isReferenceObject]
    ref_boxes = [
        d
        for d in detections
        if d.isReferenceObject
        and (not normalized_ref_type or d.label.lower() == normalized_ref_type)
    ]

    parcel_box = max(parcel_boxes, key=lambda b: b.confidence, default=None)
    ref_box = max(ref_boxes, key=lambda b: b.confidence, default=None)

    if parcel_box is None:
        return EstimationResponse(
            modelAvailable=True,
            modelUsed=f"{DETECTOR_MODEL_ID} + {DEPTH_MODEL_ID}",
            statusMessage="No parcel or shipping box was detected in the photograph. Please upload a clearer photo or enter dimensions manually.",
            warnings=["Parcel boundary could not be detected."],
            imageWidthPx=img_w,
            imageHeightPx=img_h,
            detections=detections,
            requiresManualHeight=True,
        )

    perspective_corrected, contour_w_px, contour_h_px = refine_parcel_roi_with_opencv(
        cv_img, parcel_box
    )

    warnings: list[str] = []
    mm_per_pixel: Optional[float] = None

    if ref_box is not None:
        known_ref_mm = referenceWidthMm or REFERENCE_WIDTHS_MM.get(ref_box.label)
        ref_px = max(ref_box.width, ref_box.height)
        if known_ref_mm and known_ref_mm > 0 and ref_px > 0:
            mm_per_pixel = round(float(known_ref_mm) / float(ref_px), 6)

    if mm_per_pixel is None:
        # Fallback: monocular metric depth + standard camera FOV approximation
        x1, y1 = int(parcel_box.x), int(parcel_box.y)
        x2 = min(img_w, int(parcel_box.x + parcel_box.width))
        y2 = min(img_h, int(parcel_box.y + parcel_box.height))
        parcel_depth_m = float(np.median(depth_map[y1:y2, x1:x2]))
        if parcel_depth_m > 0.1:
            focal_px = 0.85 * max(img_w, img_h)
            mm_per_pixel = round((parcel_depth_m * 1000.0) / focal_px, 6)
            warnings.append(
                "No reference object (ruler/card) detected; length and width were approximated from metric depth. Verify carefully."
            )
        else:
            return EstimationResponse(
                modelAvailable=True,
                modelUsed=f"{DETECTOR_MODEL_ID} + {DEPTH_MODEL_ID}",
                statusMessage="Parcel detected, but scale calibration failed without a reference object.",
                warnings=["Include a ruler or reference card in the photo, or enter dimensions manually."],
                imageWidthPx=img_w,
                imageHeightPx=img_h,
                parcelBox=parcel_box,
                detections=detections,
                confidenceScore=parcel_box.confidence,
                requiresManualHeight=True,
            )

    px_len = contour_w_px if contour_w_px else max(parcel_box.width, parcel_box.height)
    px_wid = contour_h_px if contour_h_px else min(parcel_box.width, parcel_box.height)
    est_len_mm = round(float(px_len) * mm_per_pixel, 1)
    est_wid_mm = round(float(px_wid) * mm_per_pixel, 1)

    est_height_mm, height_warnings = estimate_height_from_depth(depth_map, parcel_box)
    warnings.extend(height_warnings)

    status_msg = (
        "Estimated length, width, and height from pretrained vision + depth models. Please review and confirm before saving."
        if est_height_mm is not None
        else "Estimated length and width from image. Height requires manual input or an additional angle."
    )

    return EstimationResponse(
        modelAvailable=True,
        modelUsed=f"{DETECTOR_MODEL_ID} + {DEPTH_MODEL_ID}",
        statusMessage=status_msg,
        warnings=warnings,
        imageWidthPx=img_w,
        imageHeightPx=img_h,
        parcelBox=parcel_box,
        referenceBox=ref_box,
        detections=detections,
        mmPerPixel=mm_per_pixel,
        estimatedLengthMm=est_len_mm,
        estimatedWidthMm=est_wid_mm,
        estimatedHeightMm=est_height_mm,
        requiresManualHeight=True,
        confidenceScore=parcel_box.confidence,
        perspectiveCorrected=perspective_corrected,
    )

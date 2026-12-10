import io
from unittest.mock import patch

import numpy as np
from fastapi.testclient import TestClient
from PIL import Image

import app as vision_app

client = TestClient(vision_app.app)


def _make_png_bytes(width: int = 320, height: int = 240, draw_box: bool = True) -> bytes:
    img = Image.new("RGB", (width, height), color=(235, 235, 235))
    if draw_box:
        arr = np.array(img)
        arr[40:180, 60:240] = (160, 110, 70)
        img = Image.fromarray(arr)
    buf = io.BytesIO()
    img.save(buf, format="PNG")
    return buf.getvalue()


def _make_bmp_bytes() -> bytes:
    img = Image.new("RGB", (64, 64), color=(100, 100, 100))
    buf = io.BytesIO()
    img.save(buf, format="BMP")
    return buf.getvalue()


def test_health_endpoint_returns_expected_contract():
    resp = client.get("/health")
    assert resp.status_code == 200
    body = resp.json()
    assert body["status"] == "ok"
    assert body["device"] in ("cpu", "mps")
    assert isinstance(body["modelsLoaded"], bool)
    assert body["detectorModel"] == vision_app.DETECTOR_MODEL_ID
    assert body["depthModel"] == vision_app.DEPTH_MODEL_ID


def test_cpu_device_selection_forces_cpu_even_when_mps_available():
    with patch.object(vision_app.torch.backends.mps, "is_available", return_value=True):
        assert vision_app.resolve_inference_device("cpu") == "cpu"
        assert vision_app.resolve_inference_device("auto") == "mps"
    with patch.object(vision_app.torch.backends.mps, "is_available", return_value=False):
        assert vision_app.resolve_inference_device("auto") == "cpu"
        assert vision_app.resolve_inference_device("mps") == "cpu"


def test_estimate_missing_file_returns_422():
    resp = client.post("/estimate")
    assert resp.status_code == 422


def test_estimate_rejects_empty_and_corrupted_images():
    empty_resp = client.post("/estimate", files={"file": ("empty.png", b"", "image/png")})
    assert empty_resp.status_code == 400

    corrupt_resp = client.post(
        "/estimate", files={"file": ("bad.png", b"not-a-real-image", "image/png")}
    )
    assert corrupt_resp.status_code == 400


def test_estimate_rejects_unsupported_image_format():
    bmp_bytes = _make_bmp_bytes()
    resp = client.post("/estimate", files={"file": ("box.bmp", bmp_bytes, "image/bmp")})
    assert resp.status_code == 400
    assert "Unsupported image format" in resp.json()["detail"]


def test_estimate_rejects_oversized_upload():
    png_bytes = _make_png_bytes(64, 64, draw_box=False)
    with patch.object(vision_app, "MAX_UPLOAD_BYTES", len(png_bytes) - 1):
        resp = client.post("/estimate", files={"file": ("big.png", png_bytes, "image/png")})
    assert resp.status_code == 413


def test_estimate_rejects_invalid_reference_configuration():
    png_bytes = _make_png_bytes()
    bad_type = client.post(
        "/estimate",
        files={"file": ("parcel.png", png_bytes, "image/png")},
        data={"referenceObjectType": "banana"},
    )
    assert bad_type.status_code == 400

    bad_width = client.post(
        "/estimate",
        files={"file": ("parcel.png", png_bytes, "image/png")},
        data={"referenceWidthMm": "-10"},
    )
    assert bad_width.status_code == 400


def test_estimate_with_mocked_models_and_ruler_calibration():
    png_bytes = _make_png_bytes(400, 300)
    detections = [
        vision_app.BoundingBoxOut(
            label="parcel", confidence=0.88, x=60, y=40, width=180, height=140, isReferenceObject=False
        ),
        vision_app.BoundingBoxOut(
            label="ruler", confidence=0.92, x=20, y=220, width=300, height=20, isReferenceObject=True
        ),
    ]
    depth_map = np.full((300, 400), 1.5, dtype=np.float32)
    depth_map[40:180, 60:240] = 1.2  # 0.30 m parcel height above surface

    with (
        patch.object(vision_app.registry, "ensure_loaded", return_value=None),
        patch.object(vision_app.registry, "detect_objects", return_value=detections),
        patch.object(vision_app.registry, "estimate_depth_map", return_value=depth_map),
    ):
        resp = client.post("/estimate", files={"file": ("parcel.png", png_bytes, "image/png")})

    assert resp.status_code == 200
    body = resp.json()
    assert body["modelAvailable"] is True
    assert body["confidenceScore"] == 0.88
    assert body["mmPerPixel"] == 1.0  # 300 mm ruler / 300 px
    assert body["estimatedLengthMm"] > 0
    assert body["estimatedWidthMm"] > 0
    assert body["estimatedHeightMm"] == 300.0
    assert body["requiresManualHeight"] is True


def test_estimate_depth_fallback_when_no_reference_object():
    png_bytes = _make_png_bytes(400, 300)
    detections = [
        vision_app.BoundingBoxOut(
            label="parcel", confidence=0.75, x=60, y=40, width=180, height=140, isReferenceObject=False
        ),
    ]
    depth_map = np.full((300, 400), 1.7, dtype=np.float32)
    depth_map[40:180, 60:240] = 1.7  # zero delta -> height None

    with (
        patch.object(vision_app.registry, "ensure_loaded", return_value=None),
        patch.object(vision_app.registry, "detect_objects", return_value=detections),
        patch.object(vision_app.registry, "estimate_depth_map", return_value=depth_map),
    ):
        resp = client.post("/estimate", files={"file": ("parcel.png", png_bytes, "image/png")})

    assert resp.status_code == 200
    body = resp.json()
    assert body["modelAvailable"] is True
    assert body["mmPerPixel"] is not None
    assert body["estimatedHeightMm"] is None
    assert any("No reference object" in w for w in body["warnings"])


def test_estimate_when_no_parcel_detected_and_graceful_model_failure():
    png_bytes = _make_png_bytes(200, 200, draw_box=False)

    with (
        patch.object(vision_app.registry, "ensure_loaded", return_value=None),
        patch.object(vision_app.registry, "detect_objects", return_value=[]),
        patch.object(vision_app.registry, "estimate_depth_map", return_value=np.ones((200, 200), dtype=np.float32)),
    ):
        none_resp = client.post("/estimate", files={"file": ("empty_scene.png", png_bytes, "image/png")})
    assert none_resp.status_code == 200
    assert none_resp.json()["parcelBox"] is None

    with patch.object(vision_app.registry, "ensure_loaded", side_effect=RuntimeError("Offline cache miss")):
        fail_resp = client.post("/estimate", files={"file": ("parcel.png", png_bytes, "image/png")})
    assert fail_resp.status_code == 200
    fail_body = fail_resp.json()
    assert fail_body["modelAvailable"] is False
    assert fail_body["estimatedLengthMm"] is None
    assert fail_body["estimatedWidthMm"] is None
    assert fail_body["estimatedHeightMm"] is None

# CubeTwin Conveyor Vision – Python Inference Service

Isolated FastAPI inference microservice for pretrained parcel detection and monocular metric depth estimation. Designed for CPU-only execution in **Azure Container Apps** (`linux/amd64`) and local development (`mps` / `cpu`).

## Pretrained Models Used
- **Object Detection:** `IDEA-Research/grounding-dino-tiny` (zero-shot detection of `"cardboard shipping box"`, `"parcel"`, `"package"`, `"ruler"`, `"credit card"`)
- **Metric Depth Estimation:** `depth-anything/Depth-Anything-V2-Metric-Indoor-Small-hf` (lightweight metric depth model)
- **Geometry & Perspective Refinement:** OpenCV (`Canny` + `findContours` + `minAreaRect`)

## Local CPU Setup & Run

```zsh
cd CubeTwin/vision-service
python3 -m venv .venv
.venv/bin/pip install torch==2.6.0 torchvision==0.21.0 --index-url https://download.pytorch.org/whl/cpu
.venv/bin/pip install -r requirements.txt
VISION_DEVICE=cpu .venv/bin/python -m uvicorn app:app --host 127.0.0.1 --port 8001
```

Verify health:
```zsh
curl -s http://127.0.0.1:8001/health
```

## Automated Testing (`pytest`)

```zsh
cd CubeTwin/vision-service
.venv/bin/python -m pytest -v
```
All tests mock model weights and run without GPU or model downloads.

## Docker Build & Run (CPU-Only, `linux/amd64`)

```zsh
cd CubeTwin/vision-service
docker build --platform linux/amd64 -t cubetwin-vision:amd64 .
docker run --rm -p 8001:8001 --platform linux/amd64 \
  -e VISION_DEVICE=cpu \
  -v cubetwin-hf-cache:/opt/huggingface \
  cubetwin-vision:amd64
```

## Environment Variables

| Variable | Default | Description |
|---|---|---|
| `VISION_DEVICE` | `auto` (`cpu` in Docker) | Force `cpu`, `mps`, or `auto` |
| `HF_HOME` | `/opt/huggingface` (Docker) | Hugging Face model cache directory |
| `PARCEL_DETECTOR_MODEL` | `IDEA-Research/grounding-dino-tiny` | Detector model ID |
| `DEPTH_MODEL` | `depth-anything/Depth-Anything-V2-Metric-Indoor-Small-hf` | Depth model ID |
| `DETECTION_THRESHOLD` | `0.28` | Grounding DINO confidence threshold |
| `MAX_UPLOAD_BYTES` | `10485760` (10 MB) | Max upload file size |
| `MAX_CONCURRENT_INFERENCES` | `2` | Semaphore limit for concurrent CPU inference |
| `VISION_API_KEY` | `""` (disabled) | Optional shared key checked via `X-Vision-Api-Key` header |
| `UVICORN_WORKERS` | `1` | Uvicorn worker count |
| `UVICORN_TIMEOUT_KEEP_ALIVE` | `30` | Uvicorn keep-alive timeout (seconds) |

## Model Cache Strategy & Azure Container Apps Deployment

- **Why weights are not baked into the image:** Baking Hugging Face weights inflates container image size by several hundred MB–GB and slows ACR pulls/cold starts.
- **Persistent Cache in Azure Container Apps:** Mount an **Azure Files** volume at `/opt/huggingface` (`HF_HOME=/opt/huggingface`) so downloaded model weights persist across container restarts and revisions instead of relying on ephemeral container storage.
- **Concurrency & Memory:** Keep `UVICORN_WORKERS=1` per replica (each worker loads ~1.5–2.5 GB RAM in CPU mode for both models) and scale horizontally via Azure Container Apps HTTP scaling rules, with `MAX_CONCURRENT_INFERENCES=2` bounding per-replica CPU/RAM spikes.
- **Security:** Keep the Container App ingress **internal** to the Container Apps Environment (`--ingress internal`) so only the ASP.NET Core backend can reach `/estimate`, and optionally set `VISION_API_KEY` (`X-Vision-Api-Key`).

# CubeTwin Conveyor Vision – Python Inference Service

Isolated FastAPI inference microservice for pretrained parcel detection and monocular metric depth estimation.

## Pretrained Models Used
- **Object Detection:** `IDEA-Research/grounding-dino-tiny` (zero-shot detection of `"cardboard shipping box"`, `"parcel"`, `"ruler"`, `"credit card"`)
- **Metric Depth Estimation:** `depth-anything/Depth-Anything-V2-Metric-Indoor-Small-hf` (lightweight ~98 MB metric depth model)
- **Geometry & Perspective Refinement:** OpenCV (`Canny` + `findContours` + `minAreaRect`)

## Setup & Run

```zsh
cd CubeTwin/vision-service
pip3 install -r requirements.txt
uvicorn app:app --host 127.0.0.1 --port 8001
```

On first `/estimate` request, Hugging Face caches the pretrained weights locally (`~/.cache/huggingface`).
Configure `ConveyorVision:InferenceServiceUrl` in ASP.NET Core (default `http://127.0.0.1:8001`).

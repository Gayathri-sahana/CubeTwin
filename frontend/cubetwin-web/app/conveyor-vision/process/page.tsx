"use client";

import { Suspense, useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import {
  AlertCircle,
  ArrowRight,
  Camera,
  Cpu,
  Loader2,
  Play,
  RefreshCw,
} from "lucide-react";
import ConveyorVisionNav from "@/components/conveyor-vision/ConveyorVisionNav";
import DetectionOverlay from "@/components/conveyor-vision/DetectionOverlay";
import { MeasurementStatusBadge } from "@/components/conveyor-vision/MeasurementStatusBadge";
import {
  getConveyorVisionParcel,
  getConveyorVisionParcels,
  getParcelImageUrl,
  processParcelImage,
} from "@/lib/api/conveyor-vision";
import { emitNotificationsUpdated } from "@/lib/api/notifications";
import type { ConveyorVisionParcel } from "@/lib/types/conveyor-vision";
import { calculateVolumeM3, formatMetres } from "@/lib/utils/units";
import {
  filterPendingProcessingParcels,
  selectNextPendingParcelId,
} from "@/lib/utils/verification-queue";

function ProcessContent() {
  const searchParams = useSearchParams();
  const idParam = searchParams.get("id");

  const [drafts, setDrafts] = useState<ConveyorVisionParcel[]>([]);
  const [selectedId, setSelectedId] = useState<string>(idParam ?? "");
  const [parcel, setParcel] = useState<ConveyorVisionParcel | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState("");
  const [processing, setProcessing] = useState(false);
  const [error, setError] = useState("");
  const [referenceType, setReferenceType] = useState("");
  const [referenceWidthM, setReferenceWidthM] = useState("");

  const loadDrafts = useCallback(
    async (preferredId: string | null = idParam) => {
      try {
        const list = await getConveyorVisionParcels({ method: "IMAGE" });
        const pending = filterPendingProcessingParcels(list);
        setDrafts(pending);
        setLoadError("");
        setError("");

        const targetId = selectNextPendingParcelId(pending, { preferredId });
        setSelectedId(targetId);
        if (targetId) {
          const detail = await getConveyorVisionParcel(targetId);
          setParcel(detail);
        } else {
          setParcel(null);
        }
      } catch (err) {
        setLoadError(
          err instanceof Error ? err.message : "Could not load image drafts.",
        );
      } finally {
        setLoading(false);
      }
    },
    [idParam],
  );

  function handleRetryLoad() {
    setLoading(true);
    setLoadError("");
    void loadDrafts(idParam);
  }

  useEffect(() => {
    let active = true;
    getConveyorVisionParcels({ method: "IMAGE" })
      .then(async (list) => {
        if (!active) return;
        const pending = filterPendingProcessingParcels(list);
        setDrafts(pending);
        setLoadError("");
        setError("");
        const targetId = selectNextPendingParcelId(pending, {
          preferredId: idParam,
        });
        setSelectedId(targetId);
        if (targetId) {
          const detail = await getConveyorVisionParcel(targetId);
          if (active) setParcel(detail);
        } else {
          setParcel(null);
        }
      })
      .catch((err) => {
        if (active) {
          setLoadError(
            err instanceof Error ? err.message : "Could not load image drafts.",
          );
        }
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [idParam]);

  async function handleSelectParcel(id: string) {
    setSelectedId(id);
    if (!id) {
      setParcel(null);
      return;
    }
    setError("");
    try {
      setParcel(await getConveyorVisionParcel(id));
    } catch (err) {
      setError(err instanceof Error ? err.message : "Could not load parcel.");
    }
  }

  async function handleProcess() {
    if (!parcel || processing) return;
    setProcessing(true);
    setError("");
    try {
      const updated = await processParcelImage(parcel.id, {
        referenceObjectType: referenceType || undefined,
        referenceWidthM:
          Number(referenceWidthM) > 0 ? Number(referenceWidthM) : undefined,
      });
      setParcel(updated);
      const refreshed = await getConveyorVisionParcels({ method: "IMAGE" });
      setDrafts(filterPendingProcessingParcels(refreshed));
      emitNotificationsUpdated();
    } catch (err) {
      setError(
        err instanceof Error ? err.message : "Image processing failed.",
      );
    } finally {
      setProcessing(false);
    }
  }

  const detection = parcel?.detectionResult ?? null;

  return (
    <div className="mx-auto max-w-6xl space-y-6">
      <div>
        <h1 className="text-xl font-semibold text-slate-900">
          Image Processing &amp; Scale Calibration
        </h1>
        <p className="mt-1 text-sm text-slate-500">
          Run Grounding DINO Tiny object detection, Depth Anything V2 metric depth estimation, and OpenCV contour calibration on uploaded parcel photographs.
        </p>
      </div>

      <ConveyorVisionNav />

      {loading ? (
        <div className="flex min-h-48 items-center justify-center gap-2 rounded-xl border border-slate-200 bg-white text-sm text-slate-500">
          <Loader2 className="h-5 w-5 animate-spin" />
          Loading uploaded image parcels...
        </div>
      ) : loadError ? (
        <div
          role="alert"
          className="flex min-h-48 flex-col items-center justify-center rounded-xl border border-red-200 bg-red-50 px-6 text-center"
        >
          <AlertCircle className="h-8 w-8 text-red-500" />
          <p className="mt-2 text-sm font-medium text-red-900">
            Could not load uploaded image parcels
          </p>
          <p className="mt-1 max-w-md text-xs text-red-700">{loadError}</p>
          <button
            type="button"
            onClick={handleRetryLoad}
            className="mt-4 inline-flex items-center gap-1.5 rounded-lg bg-red-600 px-4 py-2 text-sm font-medium text-white hover:bg-red-700"
          >
            <RefreshCw className="h-4 w-4" />
            Retry
          </button>
        </div>
      ) : drafts.length === 0 && !parcel ? (
        <div className="flex min-h-48 flex-col items-center justify-center rounded-xl border border-dashed border-slate-200 bg-white px-6 text-center">
          <Camera className="h-8 w-8 text-slate-400" />
          <p className="mt-2 text-sm font-medium text-slate-700">
            No parcels awaiting image processing
          </p>
          <p className="mt-1 text-sm text-slate-500">
            All uploaded parcels have been processed or verified. View historical parcels in Parcel Records or upload a new photograph.
          </p>
          <div className="mt-4 flex flex-wrap justify-center gap-3">
            <Link
              href="/conveyor-vision/register"
              className="rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700"
            >
              Go to Registration
            </Link>
            <Link
              href="/conveyor-vision/records"
              className="rounded-lg border border-slate-300 bg-white px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50"
            >
              View Parcel Records
            </Link>
          </div>
        </div>
      ) : (
        <div className="grid grid-cols-1 gap-6 lg:grid-cols-3">
          <div className="space-y-4 lg:col-span-2">
            <div className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm">
              <label className="mb-2 block text-xs font-medium uppercase text-slate-500">
                Select Uploaded Image Parcel
              </label>
              <select
                value={selectedId}
                onChange={(e) => handleSelectParcel(e.target.value)}
                className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900"
              >
                {drafts.map((d) => (
                  <option key={d.id} value={d.id}>
                    {d.trackingNumber} — {d.name} ({d.measurementStatus})
                  </option>
                ))}
              </select>
            </div>

            {parcel?.imageReference && (
              <DetectionOverlay
                imageUrl={getParcelImageUrl(parcel.id)}
                alt={parcel.name}
                detectionResult={detection}
              />
            )}
          </div>

          <div className="space-y-4">
            <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
              <div className="flex items-center justify-between">
                <h2 className="text-base font-semibold text-slate-900">
                  Detection Controls
                </h2>
                {parcel && (
                  <MeasurementStatusBadge status={parcel.measurementStatus} />
                )}
              </div>

              <div className="mt-4 space-y-3">
                <label className="block">
                  <span className="mb-1 block text-xs font-medium text-slate-600">
                    Reference Object Override (optional)
                  </span>
                  <select
                    value={referenceType}
                    onChange={(e) => setReferenceType(e.target.value)}
                    className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900"
                  >
                    <option value="">Auto-detect reference object</option>
                    <option value="reference_card">
                      Reference Card (0.0856 m)
                    </option>
                    <option value="ruler">Standard Ruler (0.30 m)</option>
                    <option value="calibration_marker">
                      Calibration Marker (0.10 m)
                    </option>
                  </select>
                </label>

                <label className="block">
                  <span className="mb-1 block text-xs font-medium text-slate-600">
                    Custom Reference Width (m, optional)
                  </span>
                  <input
                    type="number"
                    min="0.001"
                    step="any"
                    value={referenceWidthM}
                    onChange={(e) => setReferenceWidthM(e.target.value)}
                    placeholder="e.g. 0.0856"
                    className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900"
                  />
                </label>

                <button
                  type="button"
                  onClick={handleProcess}
                  disabled={!parcel || processing}
                  className="inline-flex w-full items-center justify-center gap-2 rounded-lg bg-blue-600 px-4 py-2.5 text-sm font-medium text-white hover:bg-blue-700 disabled:opacity-60"
                >
                  {processing ? (
                    <Loader2 className="h-4 w-4 animate-spin" />
                  ) : (
                    <Play className="h-4 w-4" />
                  )}
                  {processing ? "Processing Image..." : "Run AI Detection"}
                </button>
              </div>

              {error && (
                <div
                  role="alert"
                  className="mt-3 flex items-start gap-2 rounded-lg border border-red-200 bg-red-50 p-3 text-xs text-red-700"
                >
                  <AlertCircle className="mt-0.5 h-4 w-4 shrink-0" />
                  <span>{error}</span>
                </div>
              )}
            </div>

            {detection && (
              <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
                <div className="flex items-center gap-2 text-sm font-semibold text-slate-900">
                  <Cpu className="h-4 w-4 text-blue-600" />
                  Pipeline Output
                </div>
                {detection.modelUsed && (
                  <p className="mt-1 text-[11px] text-slate-500">
                    Model: {detection.modelUsed}
                  </p>
                )}
                <p
                  className={`mt-2 rounded-lg border px-3 py-2 text-xs ${
                    detection.modelAvailable
                      ? "border-slate-200 bg-slate-50 text-slate-700"
                      : "border-amber-200 bg-amber-50 text-amber-800"
                  }`}
                >
                  {detection.statusMessage &&
                  /yolo|yolov8n/i.test(detection.statusMessage)
                    ? "Python AI inference service was unavailable when this image was processed. Start vision-service (uvicorn app:app --host 127.0.0.1 --port 8001) and re-run detection, or enter measurements manually."
                    : detection.statusMessage}
                </p>

                {detection.warnings && detection.warnings.length > 0 && (
                  <ul className="mt-2 list-disc space-y-1 pl-4 text-xs text-amber-700">
                    {detection.warnings.map((w, i) => (
                      <li key={i}>{w}</li>
                    ))}
                  </ul>
                )}

                <dl className="mt-4 divide-y divide-slate-100 text-sm">
                  <div className="flex justify-between py-2">
                    <dt className="text-slate-500">Estimated Length</dt>
                    <dd className="font-medium text-slate-900">
                      {detection.estimatedLengthM
                        ? formatMetres(detection.estimatedLengthM)
                        : "Not estimated"}
                    </dd>
                  </div>
                  <div className="flex justify-between py-2">
                    <dt className="text-slate-500">Estimated Width</dt>
                    <dd className="font-medium text-slate-900">
                      {detection.estimatedWidthM
                        ? formatMetres(detection.estimatedWidthM)
                        : "Not estimated"}
                    </dd>
                  </div>
                  <div className="flex justify-between py-2">
                    <dt className="text-slate-500">Height (2D View)</dt>
                    <dd className="font-medium text-amber-700">
                      {detection.estimatedHeightM
                        ? formatMetres(detection.estimatedHeightM)
                        : "Requires manual input"}
                    </dd>
                  </div>
                  <div className="flex justify-between py-2">
                    <dt className="text-slate-500">Estimated Volume</dt>
                    <dd className="font-medium text-slate-900">
                      {detection.estimatedLengthM &&
                      detection.estimatedWidthM &&
                      detection.estimatedHeightM
                        ? `${calculateVolumeM3(
                            detection.estimatedLengthM,
                            detection.estimatedWidthM,
                            detection.estimatedHeightM,
                          ).toFixed(6)} m³`
                        : "Requires all 3 dimensions"}
                    </dd>
                  </div>
                  <div className="flex justify-between py-2">
                    <dt className="text-slate-500">Detection Confidence</dt>
                    <dd className="font-medium text-slate-900">
                      {detection.confidenceScore !== null
                        ? `${Math.round(detection.confidenceScore * 100)}%`
                        : "—"}
                    </dd>
                  </div>
                  <div className="flex justify-between py-2">
                    <dt className="text-slate-500">Scale Calibration</dt>
                    <dd className="font-medium text-slate-900">
                      {detection.metresPerPixel
                        ? `${detection.metresPerPixel} m/px`
                        : "—"}
                    </dd>
                  </div>
                </dl>
              </div>
            )}

            {parcel && (
              <Link
                href={`/conveyor-vision/verify?id=${parcel.id}`}
                className="inline-flex w-full items-center justify-center gap-2 rounded-lg border border-slate-300 bg-white px-4 py-2.5 text-sm font-medium text-slate-800 hover:bg-slate-50"
              >
                Proceed to Verification
                <ArrowRight className="h-4 w-4" />
              </Link>
            )}
          </div>
        </div>
      )}
    </div>
  );
}

export default function ConveyorVisionProcessPage() {
  return (
    <Suspense
      fallback={
        <div className="mx-auto max-w-6xl py-12 text-center text-sm text-slate-500">
          Loading image processor...
        </div>
      }
    >
      <ProcessContent />
    </Suspense>
  );
}

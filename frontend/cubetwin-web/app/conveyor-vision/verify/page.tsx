"use client";

import { Suspense, useCallback, useEffect, useState, type FormEvent } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import {
  AlertCircle,
  CheckCircle2,
  CheckSquare,
  Loader2,
  RefreshCw,
  Save,
} from "lucide-react";
import ConveyorVisionNav from "@/components/conveyor-vision/ConveyorVisionNav";
import DetectionOverlay from "@/components/conveyor-vision/DetectionOverlay";
import { MeasurementStatusBadge } from "@/components/conveyor-vision/MeasurementStatusBadge";
import { TruckRouteStopSelector } from "@/components/conveyor-vision/TruckRouteStopSelector";
import {
  getConveyorVisionParcel,
  getConveyorVisionParcels,
  getParcelImageUrl,
  updateParcelMeasurements,
  verifyParcelMeasurements,
} from "@/lib/api/conveyor-vision";
import { getLoadPlans } from "@/lib/api/load-plans";
import { emitNotificationsUpdated } from "@/lib/api/notifications";
import type { ConveyorVisionParcel } from "@/lib/types/conveyor-vision";
import { findConfirmedLoadPlanForParcel } from "@/lib/utils/parcel-route-workflow";
import { calculateVolumeM3 } from "@/lib/utils/units";
import {
  filterPendingVerificationParcels,
  selectNextPendingParcelId,
} from "@/lib/utils/verification-queue";

const inputClass =
  "w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500";

function VerifyContent() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const idParam = searchParams.get("id");

  const [candidates, setCandidates] = useState<ConveyorVisionParcel[]>([]);
  const [selectedId, setSelectedId] = useState(idParam ?? "");
  const [parcel, setParcel] = useState<ConveyorVisionParcel | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState("");
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");
  const [success, setSuccess] = useState("");

  const [name, setName] = useState("");
  const [category, setCategory] = useState("");
  const [description, setDescription] = useState("");
  const [lengthM, setLengthM] = useState("");
  const [widthM, setWidthM] = useState("");
  const [heightM, setHeightM] = useState("");
  const [weightKg, setWeightKg] = useState("");
  const [fragile, setFragile] = useState(false);
  const [truckId, setTruckId] = useState("");
  const [routeId, setRouteId] = useState("");
  const [routeStopId, setRouteStopId] = useState("");
  const [confirmedPlanLookup, setConfirmedPlanLookup] = useState<{
    parcelId: string;
    planCode: string | null;
  } | null>(null);
  const [confirmCheck, setConfirmCheck] = useState(false);

  const confirmedPlanCode =
    parcel?.id && confirmedPlanLookup?.parcelId === parcel.id
      ? confirmedPlanLookup.planCode
      : null;

  function hydrateForm(p: ConveyorVisionParcel) {
    setParcel(p);
    setName(p.name);
    setCategory(p.category);
    setDescription(p.description ?? "");
    setLengthM(p.lengthM > 0 ? String(p.lengthM) : "");
    setWidthM(p.widthM > 0 ? String(p.widthM) : "");
    setHeightM(p.heightM > 0 ? String(p.heightM) : "");
    setWeightKg(p.weightKg > 0 ? String(p.weightKg) : "");
    setFragile(p.fragile);
    setTruckId(p.truckId ?? "");
    setRouteId(p.routeId ?? "");
    setRouteStopId(p.routeStopId ?? "");
    setConfirmCheck(p.measurementStatus === "VERIFIED");
  }

  useEffect(() => {
    let active = true;
    const parcelId = parcel?.id;
    if (!parcelId) {
      return;
    }
    getLoadPlans()
      .then((plans) => {
        if (!active) return;
        const locked = findConfirmedLoadPlanForParcel(plans, parcelId);
        setConfirmedPlanLookup({
          parcelId,
          planCode: locked?.planCode ?? null,
        });
      })
      .catch(() => {
        if (active) {
          setConfirmedPlanLookup({ parcelId, planCode: null });
        }
      });
    return () => {
      active = false;
    };
  }, [parcel?.id]);

  const loadQueue = useCallback(
    async (preferredId: string | null = idParam) => {
      try {
        const list = await getConveyorVisionParcels({
          method: "IMAGE",
          excludeVerified: true,
        });
        const pending = filterPendingVerificationParcels(list);
        setCandidates(pending);
        setLoadError("");
        setError("");

        const targetId = selectNextPendingParcelId(pending, { preferredId });
        setSelectedId(targetId);
        if (targetId) {
          const detail = await getConveyorVisionParcel(targetId);
          hydrateForm(detail);
        } else {
          setParcel(null);
          setTruckId("");
          setRouteId("");
          setRouteStopId("");
          setConfirmCheck(false);
        }
      } catch (err) {
        setLoadError(
          err instanceof Error
            ? err.message
            : "Could not load verification queue.",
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
    void loadQueue(idParam);
  }

  useEffect(() => {
    let active = true;
    getConveyorVisionParcels({ method: "IMAGE", excludeVerified: true })
      .then(async (list) => {
        if (!active) return;
        const pending = filterPendingVerificationParcels(list);
        setCandidates(pending);
        setLoadError("");
        setError("");
        const targetId = selectNextPendingParcelId(pending, {
          preferredId: idParam,
        });
        setSelectedId(targetId);
        if (targetId) {
          const detail = await getConveyorVisionParcel(targetId);
          if (active) hydrateForm(detail);
        } else {
          setParcel(null);
        }
      })
      .catch((err) => {
        if (active) {
          setLoadError(
            err instanceof Error
              ? err.message
              : "Could not load verification queue.",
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

  async function handleSelect(id: string) {
    setSelectedId(id);
    setSuccess("");
    setError("");
    if (!id) {
      setParcel(null);
      return;
    }
    try {
      hydrateForm(await getConveyorVisionParcel(id));
    } catch (err) {
      setError(err instanceof Error ? err.message : "Could not load parcel.");
    }
  }

  function validateNumbers(): string | null {
    const vals = [lengthM, widthM, heightM, weightKg];
    if (vals.some((v) => v.trim() === "" || !(Number(v) > 0))) {
      return "Length, width, height (m), and weight (kg) must all be positive numbers.";
    }
    return null;
  }

  const isDelivered = parcel?.status === "Delivered";
  const isRouteLocked = isDelivered || confirmedPlanCode !== null;
  const routeLockReason = isDelivered
    ? "Delivered parcels cannot change truck or route assignments."
    : confirmedPlanCode
      ? `Locked in ${confirmedPlanCode} — truck and route assignment cannot be modified.`
      : null;

  async function handleSaveDraft() {
    if (!parcel || saving) return;
    const msg = validateNumbers();
    if (msg) {
      setError(msg);
      return;
    }
    if (!isRouteLocked && routeId && !routeStopId) {
      setError("Select a destination route stop for the selected route.");
      return;
    }
    setSaving(true);
    setError("");
    setSuccess("");
    try {
      const updated = await updateParcelMeasurements(parcel.id, {
        name: name.trim() || undefined,
        category: category.trim() || undefined,
        description: description.trim() || undefined,
        lengthM: Number(lengthM),
        widthM: Number(widthM),
        heightM: Number(heightM),
        weightKg: Number(weightKg),
        fragile,
        syncRouteAssignment: !isRouteLocked,
        ...(isRouteLocked
          ? {}
          : {
              truckId: truckId || null,
              routeId: routeId || null,
              routeStopId: routeStopId || null,
            }),
      });
      hydrateForm(updated);
      setCandidates((prev) =>
        prev.map((c) => (c.id === updated.id ? updated : c)),
      );
      emitNotificationsUpdated();
      setSuccess("Estimated measurements saved.");
    } catch (err) {
      setError(
        err instanceof Error ? err.message : "Could not update measurements.",
      );
    } finally {
      setSaving(false);
    }
  }

  async function handleVerify(e: FormEvent) {
    e.preventDefault();
    if (!parcel || saving) return;
    const msg = validateNumbers();
    if (msg) {
      setError(msg);
      return;
    }
    if (!isRouteLocked && routeId && !routeStopId) {
      setError("Select a destination route stop for the selected route.");
      return;
    }
    if (!confirmCheck) {
      setError(
        "Please check the confirmation box to explicitly verify these measurements.",
      );
      return;
    }
    setSaving(true);
    setError("");
    setSuccess("");
    try {
      const verified = await verifyParcelMeasurements(parcel.id, {
        name: name.trim() || undefined,
        category: category.trim() || undefined,
        description: description.trim() || undefined,
        lengthM: Number(lengthM),
        widthM: Number(widthM),
        heightM: Number(heightM),
        weightKg: Number(weightKg),
        fragile,
        confirmVerification: true,
        syncRouteAssignment: !isRouteLocked,
        ...(isRouteLocked
          ? {}
          : {
              truckId: truckId || null,
              routeId: routeId || null,
              routeStopId: routeStopId || null,
            }),
      });
      emitNotificationsUpdated();
      if (idParam) {
        router.replace("/conveyor-vision/verify", { scroll: false });
      }
      await loadQueue(null);
      setSuccess(
        `Parcel ${verified.trackingNumber} is now VERIFIED and ready for 3D Load Planning.`,
      );
    } catch (err) {
      setError(
        err instanceof Error ? err.message : "Verification failed.",
      );
    } finally {
      setSaving(false);
    }
  }

  const lNum = Number(lengthM);
  const wNum = Number(widthM);
  const hNum = Number(heightM);
  const validVol = lNum > 0 && wNum > 0 && hNum > 0;
  const volM3 = validVol ? calculateVolumeM3(lNum, wNum, hNum) : 0;

  return (
    <div className="mx-auto max-w-6xl space-y-6">
      <div>
        <h1 className="text-xl font-semibold text-slate-900">
          Measurement Verification
        </h1>
        <p className="mt-1 text-sm text-slate-500">
          Review detected boundaries, correct or complete dimensions (especially height from 2D views), and explicitly verify before 3D Load Planning.
        </p>
      </div>

      <ConveyorVisionNav />

      {success && (
        <div
          role="status"
          className="flex items-start gap-2 rounded-xl border border-emerald-200 bg-emerald-50 p-4 text-sm text-emerald-800"
        >
          <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0" />
          <span>{success}</span>
        </div>
      )}

      {loading ? (
        <div className="flex min-h-48 items-center justify-center gap-2 rounded-xl border border-slate-200 bg-white text-sm text-slate-500">
          <Loader2 className="h-5 w-5 animate-spin" />
          Loading verification queue...
        </div>
      ) : loadError ? (
        <div
          role="alert"
          className="flex min-h-48 flex-col items-center justify-center rounded-xl border border-red-200 bg-red-50 px-6 text-center"
        >
          <AlertCircle className="h-8 w-8 text-red-500" />
          <p className="mt-2 text-sm font-medium text-red-900">
            Could not load verification queue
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
      ) : candidates.length === 0 ? (
        <div className="flex min-h-48 flex-col items-center justify-center rounded-xl border border-dashed border-slate-200 bg-white px-6 text-center">
          <CheckSquare className="h-8 w-8 text-emerald-500" />
          <p className="mt-2 text-sm font-medium text-slate-900">
            All parcels verified
          </p>
          <p className="mt-1 text-sm text-slate-500">
            All image-based parcels have been verified. Upload another parcel image or register parcels manually.
          </p>
          <Link
            href="/conveyor-vision/register"
            className="mt-4 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700"
          >
            Register Parcel
          </Link>
        </div>
      ) : (
        <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
          <div className="space-y-4">
            <div className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm">
              <label className="mb-2 block text-xs font-medium uppercase text-slate-500">
                Select Parcel to Verify
              </label>
              <select
                value={selectedId}
                onChange={(e) => handleSelect(e.target.value)}
                className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900"
              >
                {candidates.map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.trackingNumber} — {c.name} ({c.measurementStatus})
                  </option>
                ))}
              </select>
            </div>

            {parcel?.imageReference && (
              <DetectionOverlay
                imageUrl={getParcelImageUrl(parcel.id)}
                alt={parcel.name}
                detectionResult={parcel.detectionResult}
              />
            )}

            {parcel && (
              <div className="rounded-xl border border-slate-200 bg-white p-4 text-sm shadow-sm">
                <div className="flex items-center justify-between">
                  <span className="font-medium text-slate-700">
                    Current Measurement Status
                  </span>
                  <MeasurementStatusBadge status={parcel.measurementStatus} />
                </div>
                <dl className="mt-3 divide-y divide-slate-100 text-xs">
                  <div className="flex justify-between py-2">
                    <dt className="text-slate-500">Detection Confidence</dt>
                    <dd className="font-medium text-slate-900">
                      {parcel.confidenceScore !== null
                        ? `${Math.round(parcel.confidenceScore * 100)}%`
                        : "Manual / Not detected"}
                    </dd>
                  </div>
                  <div className="flex justify-between py-2">
                    <dt className="text-slate-500">Reference Calibration</dt>
                    <dd className="font-medium text-slate-900">
                      {parcel.detectionResult?.metresPerPixel
                        ? `${parcel.detectionResult.metresPerPixel} m/px (${parcel.detectionResult.referenceBox?.label ?? "reference"})`
                        : "Not calibrated"}
                    </dd>
                  </div>
                  <div className="flex justify-between py-2">
                    <dt className="text-slate-500">Load Planner Eligible</dt>
                    <dd className="font-medium text-slate-900">
                      {parcel.readyForLoadPlanner ? "Yes" : "No (Verify first)"}
                    </dd>
                  </div>
                </dl>
              </div>
            )}
          </div>

          <form
            onSubmit={handleVerify}
            className="rounded-xl border border-slate-200 bg-white p-6 shadow-sm"
          >
            <h2 className="mb-4 text-base font-semibold text-slate-900">
              Confirm &amp; Edit Measurements
            </h2>

            <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
              <label className="block">
                <span className="mb-1 block text-sm font-medium text-slate-700">
                  Parcel Name
                </span>
                <input
                  className={inputClass}
                  value={name}
                  onChange={(e) => setName(e.target.value)}
                />
              </label>
              <label className="block">
                <span className="mb-1 block text-sm font-medium text-slate-700">
                  Category
                </span>
                <input
                  className={inputClass}
                  value={category}
                  onChange={(e) => setCategory(e.target.value)}
                />
              </label>

              <label className="block">
                <span className="mb-1 block text-sm font-medium text-slate-700">
                  Length (m)
                </span>
                <input
                  className={inputClass}
                  type="number"
                  min="0"
                  step="any"
                  value={lengthM}
                  onChange={(e) => setLengthM(e.target.value)}
                />
              </label>
              <label className="block">
                <span className="mb-1 block text-sm font-medium text-slate-700">
                  Width (m)
                </span>
                <input
                  className={inputClass}
                  type="number"
                  min="0"
                  step="any"
                  value={widthM}
                  onChange={(e) => setWidthM(e.target.value)}
                />
              </label>
              <label className="block">
                <span className="mb-1 block text-sm font-medium text-slate-700">
                  Height (m)
                  <span className="ml-1 text-xs font-normal text-amber-700">
                    (Manual / 2nd view)
                  </span>
                </span>
                <input
                  className={inputClass}
                  type="number"
                  min="0"
                  step="any"
                  value={heightM}
                  onChange={(e) => setHeightM(e.target.value)}
                />
              </label>
              <label className="block">
                <span className="mb-1 block text-sm font-medium text-slate-700">
                  Weight (kg)
                </span>
                <input
                  className={inputClass}
                  type="number"
                  min="0"
                  step="any"
                  value={weightKg}
                  onChange={(e) => setWeightKg(e.target.value)}
                />
              </label>

              <TruckRouteStopSelector
                truckId={truckId}
                routeId={routeId}
                routeStopId={routeStopId}
                onChange={(next) => {
                  setTruckId(next.truckId);
                  setRouteId(next.routeId);
                  setRouteStopId(next.routeStopId);
                }}
                includeInProgressRoutes={true}
                disabled={isRouteLocked}
                disabledReason={routeLockReason}
                inputClass={inputClass}
              />

              <label className="block sm:col-span-2">
                <span className="mb-1 block text-sm font-medium text-slate-700">
                  Description
                </span>
                <textarea
                  className={inputClass}
                  rows={2}
                  value={description}
                  onChange={(e) => setDescription(e.target.value)}
                />
              </label>

              <label className="flex items-center gap-2 text-sm text-slate-700 sm:col-span-2">
                <input
                  type="checkbox"
                  checked={fragile}
                  onChange={(e) => setFragile(e.target.checked)}
                  className="h-4 w-4 rounded border-slate-300"
                />
                Fragile parcel
              </label>
            </div>

            <div className="mt-4 rounded-lg border border-slate-200 bg-slate-50 p-3 text-sm">
              <span className="text-slate-500">Calculated Volume: </span>
              <span className="font-semibold text-slate-900">
                {validVol
                  ? `${volM3.toFixed(6)} m³ (${(Math.round(volM3 * 1_000_000 * 100) / 100).toLocaleString()} cm³)`
                  : "—"}
              </span>
            </div>

            <label className="mt-4 flex items-start gap-2.5 rounded-lg border border-blue-200 bg-blue-50/70 p-3 text-sm text-slate-800">
              <input
                type="checkbox"
                checked={confirmCheck}
                onChange={(e) => setConfirmCheck(e.target.checked)}
                className="mt-0.5 h-4 w-4 rounded border-slate-300"
              />
              <span>
                I have reviewed the parcel dimensions and weight and confirm they are accurate for 3D Load Planning.
              </span>
            </label>

            {error && (
              <div
                role="alert"
                className="mt-4 flex items-start gap-2 rounded-lg border border-red-200 bg-red-50 p-3 text-sm text-red-700"
              >
                <AlertCircle className="mt-0.5 h-4 w-4 shrink-0" />
                <span>{error}</span>
              </div>
            )}

            <div className="mt-6 flex flex-wrap justify-end gap-3">
              <button
                type="button"
                onClick={handleSaveDraft}
                disabled={saving}
                className="inline-flex items-center gap-2 rounded-lg border border-slate-300 bg-white px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
              >
                <Save className="h-4 w-4" />
                Save Draft
              </button>
              <button
                type="submit"
                disabled={saving}
                className="inline-flex items-center gap-2 rounded-lg bg-emerald-600 px-5 py-2 text-sm font-medium text-white hover:bg-emerald-700 disabled:opacity-60"
              >
                {saving && <Loader2 className="h-4 w-4 animate-spin" />}
                Confirm &amp; Verify
              </button>
            </div>
          </form>
        </div>
      )}
    </div>
  );
}

export default function ConveyorVisionVerifyPage() {
  return (
    <Suspense
      fallback={
        <div className="mx-auto max-w-6xl py-12 text-center text-sm text-slate-500">
          Loading verification workspace...
        </div>
      }
    >
      <VerifyContent />
    </Suspense>
  );
}

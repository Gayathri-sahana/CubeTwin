"use client";

import { useState, type FormEvent } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import {
  Camera,
  CheckCircle2,
  ClipboardEdit,
  Loader2,
  Upload,
} from "lucide-react";
import ConveyorVisionNav from "@/components/conveyor-vision/ConveyorVisionNav";
import { TruckRouteStopSelector } from "@/components/conveyor-vision/TruckRouteStopSelector";
import {
  registerManualParcel,
  uploadParcelImage,
} from "@/lib/api/conveyor-vision";
import type { ConveyorVisionParcel } from "@/lib/types/conveyor-vision";
import { calculateVolumeM3 } from "@/lib/utils/units";

const inputClass =
  "w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500";

const categories = [
  "Standard Box",
  "Electronics",
  "Apparel",
  "Fragile Goods",
  "Industrial",
  "Medical Supplies",
  "Perishable",
];

export default function ConveyorVisionRegisterPage() {
  const router = useRouter();
  const [mode, setMode] = useState<"MANUAL" | "IMAGE">("MANUAL");

  // Manual form state
  const [name, setName] = useState("");
  const [category, setCategory] = useState("Standard Box");
  const [trackingNumber, setTrackingNumber] = useState("");
  const [truckId, setTruckId] = useState("");
  const [routeId, setRouteId] = useState("");
  const [routeStopId, setRouteStopId] = useState("");
  const [lengthM, setLengthM] = useState("");
  const [widthM, setWidthM] = useState("");
  const [heightM, setHeightM] = useState("");
  const [weightKg, setWeightKg] = useState("");
  const [description, setDescription] = useState("");
  const [fragile, setFragile] = useState(false);

  const [manualErrors, setManualErrors] = useState<Record<string, string>>({});
  const [manualSaving, setManualSaving] = useState(false);
  const [manualServerError, setManualServerError] = useState("");
  const [savedParcel, setSavedParcel] = useState<ConveyorVisionParcel | null>(
    null,
  );

  // Image upload state
  const [selectedFile, setSelectedFile] = useState<File | null>(null);
  const [previewUrl, setPreviewUrl] = useState<string>("");
  const [imgName, setImgName] = useState("");
  const [imgCategory, setImgCategory] = useState("Standard Box");
  const [imgWeightKg, setImgWeightKg] = useState("");
  const [imgDescription, setImgDescription] = useState("");
  const [imgFragile, setImgFragile] = useState(false);
  const [uploading, setUploading] = useState(false);
  const [uploadError, setUploadError] = useState("");

  const lNum = Number(lengthM);
  const wNum = Number(widthM);
  const hNum = Number(heightM);
  const validDims =
    Number.isFinite(lNum) &&
    lNum > 0 &&
    Number.isFinite(wNum) &&
    wNum > 0 &&
    Number.isFinite(hNum) &&
    hNum > 0;
  const volumeM3 = validDims ? calculateVolumeM3(lNum, wNum, hNum) : 0;
  const volumeCm3 = validDims ? Math.round(volumeM3 * 1_000_000 * 100) / 100 : 0;

  function isPositive(val: string) {
    const n = Number(val);
    return val.trim() !== "" && Number.isFinite(n) && n > 0;
  }

  async function handleManualSubmit(e: FormEvent) {
    e.preventDefault();
    if (manualSaving) return;

    const errs: Record<string, string> = {};
    if (!name.trim()) errs.name = "Parcel name is required.";
    if (!category.trim()) errs.category = "Parcel category is required.";
    if (!isPositive(lengthM)) errs.lengthM = "Enter a positive length in m.";
    if (!isPositive(widthM)) errs.widthM = "Enter a positive width in m.";
    if (!isPositive(heightM)) errs.heightM = "Enter a positive height in m.";
    if (!isPositive(weightKg)) errs.weightKg = "Enter a positive weight in kg.";
    if (routeId && !routeStopId) {
      errs.routeStopId = "Select a destination route stop for the selected route.";
    }

    setManualErrors(errs);
    setManualServerError("");
    if (Object.keys(errs).length > 0) return;

    setManualSaving(true);
    try {
      const created = await registerManualParcel({
        name: name.trim(),
        category: category.trim(),
        description: description.trim() || undefined,
        trackingNumber: trackingNumber.trim() || undefined,
        lengthM: lNum,
        widthM: wNum,
        heightM: hNum,
        weightKg: Number(weightKg),
        fragile,
        truckId: truckId || null,
        routeId: routeId || null,
        routeStopId: routeStopId || null,
      });
      setSavedParcel(created);
      setName("");
      setTrackingNumber("");
      setTruckId("");
      setRouteId("");
      setRouteStopId("");
      setLengthM("");
      setWidthM("");
      setHeightM("");
      setWeightKg("");
      setDescription("");
      setFragile(false);
    } catch (err) {
      setManualServerError(
        err instanceof Error ? err.message : "Could not register parcel.",
      );
    } finally {
      setManualSaving(false);
    }
  }

  function handleFileChange(file: File | null) {
    setUploadError("");
    if (previewUrl) URL.revokeObjectURL(previewUrl);
    if (!file) {
      setSelectedFile(null);
      setPreviewUrl("");
      return;
    }
    setSelectedFile(file);
    setPreviewUrl(URL.createObjectURL(file));
  }

  async function handleImageSubmit(e: FormEvent) {
    e.preventDefault();
    if (uploading) return;
    setUploadError("");

    if (!selectedFile) {
      setUploadError("Please select a parcel photograph to upload.");
      return;
    }

    setUploading(true);
    try {
      const formData = new FormData();
      formData.append("file", selectedFile);
      if (imgName.trim()) formData.append("name", imgName.trim());
      if (imgCategory.trim()) formData.append("category", imgCategory.trim());
      if (imgDescription.trim())
        formData.append("description", imgDescription.trim());
      if (isPositive(imgWeightKg)) formData.append("weightKg", imgWeightKg.trim());
      formData.append("fragile", String(imgFragile));

      const draft = await uploadParcelImage(formData);
      router.push(`/conveyor-vision/process?id=${draft.id}`);
    } catch (err) {
      setUploadError(
        err instanceof Error ? err.message : "Could not upload parcel image.",
      );
      setUploading(false);
    }
  }

  return (
    <div className="mx-auto max-w-5xl space-y-6">
      <div>
        <h1 className="text-xl font-semibold text-slate-900">
          Parcel Registration
        </h1>
        <p className="mt-1 text-sm text-slate-500">
          Register parcels manually (always available) or upload a photograph for AI-assisted dimensioning.
        </p>
      </div>

      <ConveyorVisionNav />

      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
        <button
          type="button"
          onClick={() => {
            setMode("MANUAL");
            setSavedParcel(null);
          }}
          className={`flex items-start gap-3 rounded-xl border p-4 text-left transition-colors ${
            mode === "MANUAL"
              ? "border-blue-600 bg-blue-50/70 ring-1 ring-blue-600"
              : "border-slate-200 bg-white hover:bg-slate-50"
          }`}
        >
          <ClipboardEdit
            className={`mt-0.5 h-5 w-5 shrink-0 ${
              mode === "MANUAL" ? "text-blue-600" : "text-slate-500"
            }`}
          />
          <div>
            <p className="text-sm font-semibold text-slate-900">
              Manual Registration
            </p>
            <p className="mt-0.5 text-xs text-slate-500">
              Enter dimensions in m and weight in kg directly. Immediately ready for 3D Load Planning.
            </p>
          </div>
        </button>

        <button
          type="button"
          onClick={() => {
            setMode("IMAGE");
            setSavedParcel(null);
          }}
          className={`flex items-start gap-3 rounded-xl border p-4 text-left transition-colors ${
            mode === "IMAGE"
              ? "border-blue-600 bg-blue-50/70 ring-1 ring-blue-600"
              : "border-slate-200 bg-white hover:bg-slate-50"
          }`}
        >
          <Camera
            className={`mt-0.5 h-5 w-5 shrink-0 ${
              mode === "IMAGE" ? "text-blue-600" : "text-slate-500"
            }`}
          />
          <div>
            <p className="text-sm font-semibold text-slate-900">
              Image-Based Registration (AI-Assisted)
            </p>
            <p className="mt-0.5 text-xs text-slate-500">
              Upload a parcel photo with a ruler or reference object, estimate dimensions, and verify before loading.
            </p>
          </div>
        </button>
      </div>

      {savedParcel && (
        <div
          role="status"
          className="flex flex-col justify-between gap-3 rounded-xl border border-emerald-200 bg-emerald-50 p-4 text-sm text-emerald-900 sm:flex-row sm:items-center"
        >
          <div className="flex items-center gap-2">
            <CheckCircle2 className="h-5 w-5 shrink-0 text-emerald-600" />
            <div>
              <p className="font-medium">
                Parcel {savedParcel.trackingNumber} ({savedParcel.name}) registered!
              </p>
              <p className="text-xs text-emerald-800">
                Volume: {savedParcel.volumeM3.toFixed(6)} m³ (
                {savedParcel.volumeCm3.toLocaleString()} cm³) · Status:{" "}
                {savedParcel.measurementStatus}
              </p>
            </div>
          </div>
          <Link
            href="/conveyor-vision/records"
            className="shrink-0 rounded-lg border border-emerald-300 bg-white px-3 py-1.5 text-xs font-medium text-emerald-800 hover:bg-emerald-100"
          >
            View in Records
          </Link>
        </div>
      )}

      {mode === "MANUAL" ? (
        <form
          onSubmit={handleManualSubmit}
          noValidate
          className="rounded-xl border border-slate-200 bg-white p-6 shadow-sm"
        >
          <h2 className="mb-4 text-base font-semibold text-slate-900">
            Manual Parcel Entry
          </h2>
          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
            <label className="block sm:col-span-2">
              <span className="mb-1 block text-sm font-medium text-slate-700">
                Tracking Number (optional)
              </span>
              <input
                className={inputClass}
                value={trackingNumber}
                onChange={(e) => setTrackingNumber(e.target.value)}
                placeholder="Auto-generated if blank"
              />
            </label>

            <div className="grid grid-cols-3 gap-3 sm:col-span-2">
              <label className="block">
                <span className="mb-1 block text-sm font-medium text-slate-700">
                  Length (m) *
                </span>
                <input
                  className={inputClass}
                  type="number"
                  min="0"
                  step="any"
                  value={lengthM}
                  onChange={(e) => setLengthM(e.target.value)}
                  placeholder="0.30"
                />
                {manualErrors.lengthM && (
                  <span className="mt-1 block text-xs text-red-600">
                    {manualErrors.lengthM}
                  </span>
                )}
              </label>
              <label className="block">
                <span className="mb-1 block text-sm font-medium text-slate-700">
                  Width (m) *
                </span>
                <input
                  className={inputClass}
                  type="number"
                  min="0"
                  step="any"
                  value={widthM}
                  onChange={(e) => setWidthM(e.target.value)}
                  placeholder="0.20"
                />
                {manualErrors.widthM && (
                  <span className="mt-1 block text-xs text-red-600">
                    {manualErrors.widthM}
                  </span>
                )}
              </label>
              <label className="block">
                <span className="mb-1 block text-sm font-medium text-slate-700">
                  Height (m) *
                </span>
                <input
                  className={inputClass}
                  type="number"
                  min="0"
                  step="any"
                  value={heightM}
                  onChange={(e) => setHeightM(e.target.value)}
                  placeholder="0.15"
                />
                {manualErrors.heightM && (
                  <span className="mt-1 block text-xs text-red-600">
                    {manualErrors.heightM}
                  </span>
                )}
              </label>
            </div>

            <label className="block">
              <span className="mb-1 block text-sm font-medium text-slate-700">
                Weight (kg) *
              </span>
              <input
                className={inputClass}
                type="number"
                min="0"
                step="any"
                value={weightKg}
                onChange={(e) => setWeightKg(e.target.value)}
                placeholder="10"
              />
              {manualErrors.weightKg && (
                <span className="mt-1 block text-xs text-red-600">
                  {manualErrors.weightKg}
                </span>
              )}
            </label>

            <label className="flex items-center gap-2 self-end pb-2.5 text-sm text-slate-700">
              <input
                type="checkbox"
                checked={fragile}
                onChange={(e) => setFragile(e.target.checked)}
                className="h-4 w-4 rounded border-slate-300"
              />
              Fragile Parcel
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
              includeInProgressRoutes={false}
              inputClass={inputClass}
            />
            {manualErrors.routeStopId && (
              <p className="text-xs text-red-600 sm:col-span-2">
                {manualErrors.routeStopId}
              </p>
            )}

            <label className="block">
              <span className="mb-1 block text-sm font-medium text-slate-700">
                Parcel Name *
              </span>
              <input
                className={inputClass}
                value={name}
                onChange={(e) => setName(e.target.value)}
                placeholder="e.g. Server Rack Unit A"
              />
              {manualErrors.name && (
                <span className="mt-1 block text-xs text-red-600">
                  {manualErrors.name}
                </span>
              )}
            </label>

            <label className="block">
              <span className="mb-1 block text-sm font-medium text-slate-700">
                Category *
              </span>
              <input
                className={inputClass}
                list="cv-categories"
                value={category}
                onChange={(e) => setCategory(e.target.value)}
              />
              <datalist id="cv-categories">
                {categories.map((c) => (
                  <option key={c} value={c} />
                ))}
              </datalist>
              {manualErrors.category && (
                <span className="mt-1 block text-xs text-red-600">
                  {manualErrors.category}
                </span>
              )}
            </label>

            <label className="block sm:col-span-2">
              <span className="mb-1 block text-sm font-medium text-slate-700">
                Description (optional)
              </span>
              <textarea
                className={inputClass}
                rows={2}
                value={description}
                onChange={(e) => setDescription(e.target.value)}
                placeholder="Notes for handling or load planning..."
              />
            </label>
          </div>

          <div className="mt-5 grid grid-cols-1 gap-3 rounded-lg border border-slate-200 bg-slate-50 p-4 sm:grid-cols-2">
            <div>
              <p className="text-xs font-medium uppercase text-slate-500">
                Calculated Volume (m³)
              </p>
              <p className="mt-1 text-lg font-semibold text-slate-900">
                {validDims ? `${volumeM3.toFixed(6)} m³` : "—"}
              </p>
            </div>
            <div>
              <p className="text-xs font-medium uppercase text-slate-500">
                Calculated Volume (cm³)
              </p>
              <p className="mt-1 text-lg font-semibold text-slate-900">
                {validDims ? `${volumeCm3.toLocaleString()} cm³` : "—"}
              </p>
            </div>
          </div>

          {manualServerError && (
            <p
              role="alert"
              className="mt-4 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700"
            >
              {manualServerError}
            </p>
          )}

          <div className="mt-6 flex justify-end">
            <button
              type="submit"
              disabled={manualSaving}
              className="inline-flex items-center gap-2 rounded-lg bg-blue-600 px-5 py-2.5 text-sm font-medium text-white hover:bg-blue-700 disabled:opacity-60"
            >
              {manualSaving && <Loader2 className="h-4 w-4 animate-spin" />}
              {manualSaving ? "Saving Parcel..." : "Save Manual Parcel"}
            </button>
          </div>
        </form>
      ) : (
        <form
          onSubmit={handleImageSubmit}
          className="rounded-xl border border-slate-200 bg-white p-6 shadow-sm"
        >
          <h2 className="mb-1 text-base font-semibold text-slate-900">
            Upload Parcel Photograph
          </h2>
          <p className="mb-4 text-xs text-slate-500">
            Include a visible ruler, credit-card-sized reference, or 100 mm calibration marker beside the parcel for scale calibration.
          </p>

          <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
            <div className="space-y-4">
              <label className="flex cursor-pointer flex-col items-center justify-center rounded-xl border-2 border-dashed border-slate-300 bg-slate-50 px-4 py-8 text-center hover:border-blue-400 hover:bg-blue-50/40">
                <Upload className="h-8 w-8 text-slate-400" />
                <span className="mt-2 text-sm font-medium text-slate-700">
                  {selectedFile
                    ? selectedFile.name
                    : "Choose a parcel image (.jpg, .png, .webp)"}
                </span>
                <span className="mt-1 text-xs text-slate-500">
                  Maximum file size: 10 MB
                </span>
                <input
                  type="file"
                  accept=".jpg,.jpeg,.png,.webp,image/jpeg,image/png,image/webp"
                  className="hidden"
                  onChange={(e) =>
                    handleFileChange(e.target.files?.[0] ?? null)
                  }
                />
              </label>

              {previewUrl && (
                <div className="overflow-hidden rounded-xl border border-slate-200 bg-slate-950">
                  {/* eslint-disable-next-line @next/next/no-img-element */}
                  <img
                    src={previewUrl}
                    alt="Parcel upload preview"
                    className="max-h-64 w-full object-contain"
                  />
                </div>
              )}
            </div>

            <div className="space-y-4">
              <label className="block">
                <span className="mb-1 block text-sm font-medium text-slate-700">
                  Parcel Name (optional)
                </span>
                <input
                  className={inputClass}
                  value={imgName}
                  onChange={(e) => setImgName(e.target.value)}
                  placeholder="e.g. Incoming Carton #42"
                />
              </label>
              <label className="block">
                <span className="mb-1 block text-sm font-medium text-slate-700">
                  Category
                </span>
                <input
                  className={inputClass}
                  list="cv-categories-img"
                  value={imgCategory}
                  onChange={(e) => setImgCategory(e.target.value)}
                />
                <datalist id="cv-categories-img">
                  {categories.map((c) => (
                    <option key={c} value={c} />
                  ))}
                </datalist>
              </label>
              <label className="block">
                <span className="mb-1 block text-sm font-medium text-slate-700">
                  Weight (kg, optional now)
                </span>
                <input
                  className={inputClass}
                  type="number"
                  min="0"
                  step="any"
                  value={imgWeightKg}
                  onChange={(e) => setImgWeightKg(e.target.value)}
                  placeholder="Can be entered during verification"
                />
              </label>
              <label className="block">
                <span className="mb-1 block text-sm font-medium text-slate-700">
                  Description (optional)
                </span>
                <textarea
                  className={inputClass}
                  rows={2}
                  value={imgDescription}
                  onChange={(e) => setImgDescription(e.target.value)}
                />
              </label>
              <label className="flex items-center gap-2 text-sm text-slate-700">
                <input
                  type="checkbox"
                  checked={imgFragile}
                  onChange={(e) => setImgFragile(e.target.checked)}
                  className="h-4 w-4 rounded border-slate-300"
                />
                Fragile parcel
              </label>
            </div>
          </div>

          {uploadError && (
            <p
              role="alert"
              className="mt-4 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700"
            >
              {uploadError}
            </p>
          )}

          <div className="mt-6 flex justify-end">
            <button
              type="submit"
              disabled={uploading}
              className="inline-flex items-center gap-2 rounded-lg bg-blue-600 px-5 py-2.5 text-sm font-medium text-white hover:bg-blue-700 disabled:opacity-60"
            >
              {uploading && <Loader2 className="h-4 w-4 animate-spin" />}
              {uploading
                ? "Uploading..."
                : "Upload & Continue to Processing"}
            </button>
          </div>
        </form>
      )}
    </div>
  );
}

"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import {
  AlertCircle,
  Eye,
  Loader2,
  Search,
  X,
} from "lucide-react";
import ConveyorVisionNav from "@/components/conveyor-vision/ConveyorVisionNav";
import DetectionOverlay from "@/components/conveyor-vision/DetectionOverlay";
import {
  MeasurementStatusBadge,
  RegistrationMethodBadge,
} from "@/components/conveyor-vision/MeasurementStatusBadge";
import {
  getConveyorVisionParcels,
  getParcelImageUrl,
} from "@/lib/api/conveyor-vision";
import { getTrucks } from "@/lib/api/trucks";
import {
  measurementStatuses,
  registrationMethods,
  type ConveyorVisionParcel,
  type MeasurementStatus,
  type RegistrationMethod,
} from "@/lib/types/conveyor-vision";
import { formatDimensionsM } from "@/lib/utils/units";

export default function ConveyorVisionRecordsPage() {
  const [parcels, setParcels] = useState<ConveyorVisionParcel[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [search, setSearch] = useState("");
  const [methodFilter, setMethodFilter] = useState<RegistrationMethod | "All">(
    "All",
  );
  const [statusFilter, setStatusFilter] = useState<MeasurementStatus | "All">(
    "All",
  );
  const [viewing, setViewing] = useState<ConveyorVisionParcel | null>(null);
  const [truckCodeById, setTruckCodeById] = useState<Record<string, string>>({});

  useEffect(() => {
    let active = true;
    getTrucks()
      .then((trucks) => {
        if (!active) return;
        const map: Record<string, string> = {};
        for (const t of trucks) {
          map[t.id] = t.truckCode;
        }
        setTruckCodeById(map);
      })
      .catch(() => {
        // Keep empty lookup map on transient fleet error
      });
    return () => {
      active = false;
    };
  }, []);

  async function loadRecords() {
    setLoading(true);
    setError("");
    try {
      setParcels(
        await getConveyorVisionParcels({
          search,
          method: methodFilter,
          status: statusFilter,
        }),
      );
    } catch (err) {
      setError(
        err instanceof Error
          ? err.message
          : "Could not load Conveyor Vision records.",
      );
    } finally {
      setLoading(false);
    }
  }

  useEffect(() => {
    let cancelled = false;
    getConveyorVisionParcels({
      search,
      method: methodFilter,
      status: statusFilter,
    })
      .then((res) => {
        if (!cancelled) {
          setParcels(res);
          setError("");
        }
      })
      .catch((err) => {
        if (!cancelled) {
          setError(
            err instanceof Error
              ? err.message
              : "Could not load Conveyor Vision records.",
          );
        }
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [methodFilter, statusFilter]);

  return (
    <div className="mx-auto max-w-7xl space-y-6">
      <div>
        <h1 className="text-xl font-semibold text-slate-900">
          Conveyor Vision Parcel Records
        </h1>
        <p className="mt-1 text-sm text-slate-500">
          Search and filter all registered parcels by registration method and measurement verification status.
        </p>
      </div>

      <ConveyorVisionNav />

      <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
        <div className="mb-4 flex flex-col gap-3 md:flex-row md:items-center">
          <div className="relative flex-1">
            <Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-slate-400" />
            <input
              type="search"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              onKeyDown={(e) => e.key === "Enter" && loadRecords()}
              placeholder="Search by tracking #, parcel name, category, or destination"
              className="w-full rounded-lg border border-slate-300 py-2 pl-9 pr-3 text-sm text-slate-900 focus:border-blue-500 focus:outline-none"
            />
          </div>

          <select
            value={methodFilter}
            onChange={(e) =>
              setMethodFilter(e.target.value as RegistrationMethod | "All")
            }
            aria-label="Filter by registration method"
            className="rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900"
          >
            <option value="All">All methods</option>
            {registrationMethods.map((m) => (
              <option key={m} value={m}>
                {m}
              </option>
            ))}
          </select>

          <select
            value={statusFilter}
            onChange={(e) =>
              setStatusFilter(e.target.value as MeasurementStatus | "All")
            }
            aria-label="Filter by measurement status"
            className="rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900"
          >
            <option value="All">All statuses</option>
            {measurementStatuses.map((s) => (
              <option key={s} value={s}>
                {s}
              </option>
            ))}
          </select>

          <button
            type="button"
            onClick={loadRecords}
            className="rounded-lg bg-slate-900 px-4 py-2 text-sm font-medium text-white hover:bg-slate-800"
          >
            Search
          </button>
        </div>

        {loading ? (
          <div className="flex min-h-48 items-center justify-center gap-2 text-sm text-slate-500">
            <Loader2 className="h-5 w-5 animate-spin" />
            Loading parcel records...
          </div>
        ) : error ? (
          <div
            role="alert"
            className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-red-200 bg-red-50 px-6 text-center"
          >
            <AlertCircle className="h-6 w-6 text-red-500" />
            <p className="mt-2 text-sm font-medium text-red-800">{error}</p>
          </div>
        ) : parcels.length === 0 ? (
          <div className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-6 text-center">
            <p className="text-sm font-medium text-slate-700">
              No matching parcel records
            </p>
          </div>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[960px] text-left text-sm">
              <thead>
                <tr className="border-b border-slate-200 text-xs uppercase text-slate-500">
                  <th className="py-2 pr-4 font-medium">Tracking #</th>
                  <th className="py-2 pr-4 font-medium">Name &amp; Category</th>
                  <th className="py-2 pr-4 font-medium">Truck</th>
                  <th className="py-2 pr-4 font-medium">Route ID</th>
                  <th className="py-2 pr-4 font-medium">Destination</th>
                  <th className="py-2 pr-4 font-medium">Stop Sequence</th>
                  <th className="py-2 pr-4 font-medium">Dimensions (m)</th>
                  <th className="py-2 pr-4 font-medium">Weight</th>
                  <th className="py-2 pr-4 font-medium">Measurement</th>
                  <th className="py-2 pr-4 font-medium">Method</th>
                  <th className="py-2 pr-4 font-medium">AI Confidence</th>
                  <th className="py-2 text-right font-medium">Actions</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100">
                {parcels.map((p) => (
                  <tr key={p.id} className="hover:bg-slate-50">
                    <td className="py-3 pr-4 font-medium text-slate-900">
                      {p.trackingNumber}
                    </td>
                    <td className="py-3 pr-4">
                      <p className="font-medium text-slate-900">{p.name}</p>
                      <p className="text-xs text-slate-500">{p.category}</p>
                    </td>
                    <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                      {p.truckId ? (truckCodeById[p.truckId] ?? "Assigned") : "Unassigned"}
                    </td>
                    <td className="whitespace-nowrap py-3 pr-4">
                      {p.routeCode ? (
                        <span className="inline-flex rounded-md bg-blue-50 px-2 py-0.5 text-xs font-medium text-blue-700">
                          {p.routeCode}
                        </span>
                      ) : (
                        <span className="text-xs text-slate-400">Unassigned</span>
                      )}
                    </td>
                    <td className="py-3 pr-4 text-slate-700">
                      {p.routeCode ? (
                        <div>
                          <p className="font-medium text-slate-900">{p.destination}</p>
                          {p.routeStopName && (
                            <p className="text-xs text-slate-500">{p.routeStopName}</p>
                          )}
                        </div>
                      ) : (
                        <span className="text-slate-400">{p.destination || "—"}</span>
                      )}
                    </td>
                    <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                      {p.routeStopSequence !== null ? `#${p.routeStopSequence}` : "—"}
                    </td>
                    <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                      {formatDimensionsM(p.lengthM, p.widthM, p.heightM)}
                    </td>
                    <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                      {p.weightKg} kg
                    </td>
                    <td className="py-3 pr-4">
                      <MeasurementStatusBadge status={p.measurementStatus} />
                    </td>
                    <td className="py-3 pr-4">
                      <RegistrationMethodBadge
                        method={p.registrationMethod}
                        aiDetected={p.aiDetected}
                      />
                    </td>
                    <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                      {p.confidenceScore !== null
                        ? `${Math.round(p.confidenceScore * 100)}%`
                        : "—"}
                    </td>
                    <td className="py-3 text-right">
                      <div className="flex justify-end gap-2">
                        {p.registrationMethod === "IMAGE" &&
                          p.measurementStatus !== "VERIFIED" && (
                            <Link
                              href={`/conveyor-vision/verify?id=${p.id}`}
                              className="rounded-md border border-slate-200 px-2.5 py-1 text-xs font-medium text-blue-600 hover:bg-blue-50"
                            >
                              Verify
                            </Link>
                          )}
                        <button
                          type="button"
                          onClick={() => setViewing(p)}
                          className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100 hover:text-slate-900"
                          aria-label={`View ${p.trackingNumber}`}
                        >
                          <Eye className="h-4 w-4" />
                        </button>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {viewing && (
        <div className="fixed inset-0 z-50 flex justify-end">
          <div
            className="absolute inset-0 bg-slate-900/50"
            onClick={() => setViewing(null)}
            aria-hidden="true"
          />
          <aside
            role="dialog"
            aria-modal="true"
            aria-label="Parcel record details"
            className="relative h-full w-full max-w-md overflow-y-auto bg-white p-6 shadow-xl"
          >
            <div className="mb-4 flex items-start justify-between">
              <div>
                <p className="text-xs text-slate-500">
                  {viewing.trackingNumber}
                </p>
                <h2 className="text-lg font-semibold text-slate-900">
                  {viewing.name}
                </h2>
              </div>
              <button
                type="button"
                onClick={() => setViewing(null)}
                className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100"
                aria-label="Close details"
              >
                <X className="h-5 w-5" />
              </button>
            </div>

            {viewing.imageReference && (
              <div className="mb-4">
                <DetectionOverlay
                  imageUrl={getParcelImageUrl(viewing.id)}
                  alt={viewing.name}
                  detectionResult={viewing.detectionResult}
                />
              </div>
            )}

            <dl className="divide-y divide-slate-100 text-sm">
              <div className="flex justify-between py-2.5">
                <dt className="text-slate-500">Category</dt>
                <dd className="font-medium text-slate-900">
                  {viewing.category}
                </dd>
              </div>
              <div className="flex justify-between py-2.5">
                <dt className="text-slate-500">Truck</dt>
                <dd className="font-medium text-slate-900">
                  {viewing.truckId
                    ? (truckCodeById[viewing.truckId] ?? "Assigned")
                    : "Unassigned"}
                </dd>
              </div>
              <div className="flex justify-between py-2.5">
                <dt className="text-slate-500">Route</dt>
                <dd className="font-medium text-slate-900">
                  {viewing.routeCode
                    ? `${viewing.routeCode}${viewing.routeName ? ` (${viewing.routeName})` : ""}`
                    : "Unassigned"}
                </dd>
              </div>
              <div className="flex justify-between py-2.5">
                <dt className="text-slate-500">Destination / Stop</dt>
                <dd className="font-medium text-slate-900">
                  {viewing.routeStopSequence !== null
                    ? `Stop #${viewing.routeStopSequence} — ${viewing.destination}`
                    : viewing.destination || "—"}
                </dd>
              </div>
              <div className="flex justify-between py-2.5">
                <dt className="text-slate-500">Dimensions</dt>
                <dd className="font-medium text-slate-900">
                  {formatDimensionsM(viewing.lengthM, viewing.widthM, viewing.heightM)}
                </dd>
              </div>
              <div className="flex justify-between py-2.5">
                <dt className="text-slate-500">Dimensions (mm equiv.)</dt>
                <dd className="font-medium text-slate-900">
                  {Math.round(viewing.lengthM * 1000)} × {Math.round(viewing.widthM * 1000)} × {Math.round(viewing.heightM * 1000)} mm
                </dd>
              </div>
              <div className="flex justify-between py-2.5">
                <dt className="text-slate-500">Volume</dt>
                <dd className="font-medium text-slate-900">
                  {viewing.volumeM3.toFixed(6)} m³ (
                  {viewing.volumeCm3.toLocaleString()} cm³)
                </dd>
              </div>
              <div className="flex justify-between py-2.5">
                <dt className="text-slate-500">Weight</dt>
                <dd className="font-medium text-slate-900">
                  {viewing.weightKg} kg
                </dd>
              </div>
              <div className="flex justify-between py-2.5">
                <dt className="text-slate-500">Registration Method</dt>
                <dd>
                  <RegistrationMethodBadge
                    method={viewing.registrationMethod}
                    aiDetected={viewing.aiDetected}
                  />
                </dd>
              </div>
              <div className="flex justify-between py-2.5">
                <dt className="text-slate-500">Measurement Source</dt>
                <dd className="font-medium text-slate-900">
                  {viewing.aiDetected
                    ? viewing.confidenceScore !== null
                      ? `AI Detection (${Math.round(viewing.confidenceScore * 100)}% confidence)`
                      : "AI Detection"
                    : viewing.registrationMethod === "IMAGE"
                      ? "Manual measurement (image attached)"
                      : "Manual registration"}
                </dd>
              </div>
              <div className="flex justify-between py-2.5">
                <dt className="text-slate-500">Measurement Status</dt>
                <dd>
                  <MeasurementStatusBadge status={viewing.measurementStatus} />
                </dd>
              </div>
              {viewing.description && (
                <div className="py-2.5">
                  <dt className="text-slate-500">Description</dt>
                  <dd className="mt-1 text-slate-800">{viewing.description}</dd>
                </div>
              )}
            </dl>
          </aside>
        </div>
      )}
    </div>
  );
}

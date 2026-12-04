"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import {
  AlertCircle,
  Box,
  Camera,
  CheckCircle2,
  Clock,
  Cpu,
  Loader2,
  Package,
  PlusCircle,
} from "lucide-react";
import ConveyorVisionNav from "@/components/conveyor-vision/ConveyorVisionNav";
import {
  MeasurementStatusBadge,
  RegistrationMethodBadge,
} from "@/components/conveyor-vision/MeasurementStatusBadge";
import { getConveyorVisionDashboard } from "@/lib/api/conveyor-vision";
import type { ConveyorVisionDashboard } from "@/lib/types/conveyor-vision";
import { formatDimensionsM } from "@/lib/utils/units";

export default function ConveyorVisionDashboardPage() {
  const [data, setData] = useState<ConveyorVisionDashboard | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");

  async function loadDashboard() {
    setLoading(true);
    setError("");
    try {
      setData(await getConveyorVisionDashboard());
    } catch (err) {
      setError(
        err instanceof Error
          ? err.message
          : "Could not load Conveyor Vision dashboard.",
      );
    } finally {
      setLoading(false);
    }
  }

  useEffect(() => {
    let cancelled = false;
    getConveyorVisionDashboard()
      .then((res) => {
        if (!cancelled) {
          setData(res);
          setError("");
        }
      })
      .catch((err) => {
        if (!cancelled) {
          setError(
            err instanceof Error
              ? err.message
              : "Could not load Conveyor Vision dashboard.",
          );
        }
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const kpis = data
    ? [
        { label: "Total Registered Parcels", value: data.totalParcels, icon: Package },
        { label: "Manual Registrations", value: data.manualParcels, icon: PlusCircle },
        { label: "Image-Processed Parcels", value: data.imageProcessedParcels, icon: Camera },
        { label: "Pending Verification", value: data.pendingVerificationCount, icon: Clock },
        { label: "Load Planner Ready", value: data.loadPlannerReadyCount, icon: Box },
      ]
    : [];

  return (
    <div className="mx-auto max-w-7xl space-y-6">
      <section className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
        <div>
          <h1 className="text-xl font-semibold text-slate-900">
            Conveyor Vision
          </h1>
          <p className="mt-1 text-sm text-slate-500">
            Optional parcel registration, AI-assisted dimensioning, and measurement verification for 3D Load Planning.
          </p>
        </div>
        <Link
          href="/conveyor-vision/register"
          className="inline-flex items-center justify-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700"
        >
          <PlusCircle className="h-4 w-4" />
          Register Parcel
        </Link>
      </section>

      <ConveyorVisionNav />

      {loading ? (
        <div className="flex min-h-48 items-center justify-center gap-2 rounded-xl border border-slate-200 bg-white text-sm text-slate-500">
          <Loader2 className="h-5 w-5 animate-spin" />
          Loading Conveyor Vision overview...
        </div>
      ) : error ? (
        <div
          role="alert"
          className="flex min-h-48 flex-col items-center justify-center rounded-xl border border-red-200 bg-red-50 px-6 text-center"
        >
          <AlertCircle className="h-6 w-6 text-red-500" />
          <p className="mt-2 text-sm font-medium text-red-800">
            Could not load Conveyor Vision
          </p>
          <p className="mt-1 max-w-md text-sm text-red-700">{error}</p>
          <button
            type="button"
            onClick={loadDashboard}
            className="mt-4 rounded-lg border border-red-300 bg-white px-4 py-2 text-sm font-medium text-red-700 hover:bg-red-50"
          >
            Try again
          </button>
        </div>
      ) : data ? (
        <>
          <div
            className={`flex items-start gap-3 rounded-xl border px-4 py-3 text-sm ${
              data.modelAvailable
                ? "border-emerald-200 bg-emerald-50 text-emerald-900"
                : "border-amber-200 bg-amber-50 text-amber-900"
            }`}
          >
            {data.modelAvailable ? (
              <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-emerald-600" />
            ) : (
              <Cpu className="mt-0.5 h-4 w-4 shrink-0 text-amber-600" />
            )}
            <div>
              <p className="font-medium">
                {data.modelAvailable
                  ? "ONNX Computer Vision Model Active"
                  : "ONNX Model Weights Not Configured (Manual Mode Fully Operational)"}
              </p>
              <p className="mt-0.5 text-xs opacity-90">{data.modelStatusMessage}</p>
            </div>
          </div>

          <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-5">
            {kpis.map(({ label, value, icon: Icon }) => (
              <div
                key={label}
                className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm"
              >
                <div className="flex items-start justify-between">
                  <p className="text-sm font-medium text-slate-500">{label}</p>
                  <div className="rounded-lg bg-blue-50 p-2 text-blue-600">
                    <Icon className="h-5 w-5" />
                  </div>
                </div>
                <p className="mt-3 text-2xl font-semibold text-slate-900">
                  {value}
                </p>
              </div>
            ))}
          </section>

          <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
            <div className="mb-4 flex items-center justify-between">
              <h2 className="text-base font-semibold text-slate-900">
                Recently Registered Parcels
              </h2>
              <Link
                href="/conveyor-vision/records"
                className="text-sm font-medium text-blue-600 hover:underline"
              >
                View all records
              </Link>
            </div>

            {data.recentParcels.length === 0 ? (
              <div className="flex min-h-36 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-6 text-center">
                <p className="text-sm font-medium text-slate-700">
                  No parcels registered yet
                </p>
                <p className="mt-1 text-sm text-slate-500">
                  Register a parcel manually or upload a photograph to begin.
                </p>
              </div>
            ) : (
              <div className="overflow-x-auto">
                <table className="w-full min-w-[780px] text-left text-sm">
                  <thead>
                    <tr className="border-b border-slate-200 text-xs uppercase text-slate-500">
                      <th className="py-2 pr-4 font-medium">Tracking #</th>
                      <th className="py-2 pr-4 font-medium">Parcel Name</th>
                      <th className="py-2 pr-4 font-medium">Dimensions</th>
                      <th className="py-2 pr-4 font-medium">Volume</th>
                      <th className="py-2 pr-4 font-medium">Weight</th>
                      <th className="py-2 pr-4 font-medium">Method</th>
                      <th className="py-2 pr-4 font-medium">Measurement</th>
                      <th className="py-2 text-right font-medium">Action</th>
                    </tr>
                  </thead>
                  <tbody className="divide-y divide-slate-100">
                    {data.recentParcels.map((p) => (
                      <tr key={p.id} className="hover:bg-slate-50">
                        <td className="py-3 pr-4 font-medium text-slate-900">
                          {p.trackingNumber}
                        </td>
                        <td className="py-3 pr-4 text-slate-700">{p.name}</td>
                        <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                          {formatDimensionsM(p.lengthM, p.widthM, p.heightM)}
                        </td>
                        <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                          {p.volumeM3.toFixed(4)} m³
                        </td>
                        <td className="whitespace-nowrap py-3 pr-4 text-slate-700">
                          {p.weightKg} kg
                        </td>
                        <td className="py-3 pr-4">
                          <RegistrationMethodBadge
                            method={p.registrationMethod}
                            aiDetected={p.aiDetected}
                          />
                        </td>
                        <td className="py-3 pr-4">
                          <MeasurementStatusBadge status={p.measurementStatus} />
                        </td>
                        <td className="py-3 text-right">
                          {p.measurementStatus === "PENDING" ? (
                            <Link
                              href={`/conveyor-vision/process?id=${p.id}`}
                              className="text-sm font-medium text-blue-600 hover:underline"
                            >
                              Process
                            </Link>
                          ) : p.measurementStatus === "ESTIMATED" ? (
                            <Link
                              href={`/conveyor-vision/verify?id=${p.id}`}
                              className="text-sm font-medium text-blue-600 hover:underline"
                            >
                              Verify
                            </Link>
                          ) : (
                            <Link
                              href="/conveyor-vision/records"
                              className="text-sm font-medium text-slate-600 hover:underline"
                            >
                              View
                            </Link>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>
        </>
      ) : null}
    </div>
  );
}

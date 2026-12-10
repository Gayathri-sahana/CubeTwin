"use client";

import { useEffect, useState } from "react";
import { Loader2, ShieldCheck, Truck, X } from "lucide-react";
import { getDriver } from "@/lib/api/drivers";
import type { DriverDetail } from "@/lib/types/driver";
import {
  getDriverAvailabilityBadge,
  getLicenceStatusBadge,
} from "@/lib/utils/driver-management";

type DriverDetailModalProps = {
  driverId: string;
  canManage?: boolean;
  onClose: () => void;
  onReleaseAssignment: (assignmentId: string) => Promise<void>;
};

export default function DriverDetailModal({
  driverId,
  canManage = true,
  onClose,
  onReleaseAssignment,
}: DriverDetailModalProps) {
  const [detail, setDetail] = useState<DriverDetail | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [releasing, setReleasing] = useState(false);

  useEffect(() => {
    let active = true;
    getDriver(driverId)
      .then((data) => {
        if (active) setDetail(data);
      })
      .catch((err) => {
        if (active) {
          setError(err instanceof Error ? err.message : "Could not load driver profile.");
        }
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [driverId]);

  async function handleRelease(assignmentId: string) {
    if (releasing) return;
    setReleasing(true);
    setError("");
    try {
      await onReleaseAssignment(assignmentId);
      const updated = await getDriver(driverId);
      setDetail(updated);
    } catch (err) {
      setError(err instanceof Error ? err.message : "Could not release assignment.");
    } finally {
      setReleasing(false);
    }
  }

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4">
      <div
        className="absolute inset-0 bg-slate-900/50"
        onClick={onClose}
        aria-hidden="true"
      />
      <div
        role="dialog"
        aria-modal="true"
        aria-label="Driver profile"
        className="relative max-h-[85vh] w-full max-w-2xl overflow-y-auto rounded-xl bg-white p-6 shadow-xl"
      >
        <div className="mb-4 flex items-center justify-between">
          <h2 className="text-base font-semibold text-slate-900">Driver Profile</h2>
          <button
            type="button"
            onClick={onClose}
            className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100"
            aria-label="Close driver profile"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        {loading ? (
          <div className="flex min-h-40 items-center justify-center gap-2 text-sm text-slate-500">
            <Loader2 className="h-5 w-5 animate-spin" />
            Loading driver profile...
          </div>
        ) : error && !detail ? (
          <p className="rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700">
            {error}
          </p>
        ) : detail ? (
          <div className="space-y-5">
            <div className="flex flex-wrap items-start justify-between gap-3 rounded-lg border border-slate-200 bg-slate-50 p-4">
              <div>
                <p className="text-xs font-semibold uppercase tracking-wide text-slate-500">
                  {detail.driverCode}
                </p>
                <h3 className="text-lg font-semibold text-slate-900">{detail.fullName}</h3>
                <p className="mt-0.5 text-sm text-slate-600">
                  {detail.phoneNumber || "No phone number recorded"}
                </p>
              </div>
              <div className="flex flex-wrap gap-2">
                {(() => {
                  const avail = getDriverAvailabilityBadge(detail.availabilityStatus);
                  const licence = getLicenceStatusBadge(detail.licenceStatus);
                  return (
                    <>
                      <span
                        className={`inline-flex items-center rounded-full border px-2.5 py-0.5 text-xs font-medium ${avail.className}`}
                      >
                        {avail.label}
                      </span>
                      <span
                        className={`inline-flex items-center gap-1 rounded-full border px-2.5 py-0.5 text-xs font-medium ${licence.className}`}
                      >
                        <ShieldCheck className="h-3.5 w-3.5" />
                        Licence: {licence.label}
                      </span>
                    </>
                  );
                })()}
              </div>
            </div>

            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              <div className="rounded-lg border border-slate-200 p-3">
                <p className="text-xs font-medium text-slate-500">Driving Licence (Masked)</p>
                <p className="mt-1 font-mono text-sm text-slate-900">
                  {detail.maskedDrivingLicenceNumber ?? "Not provided"}
                </p>
              </div>
              <div className="rounded-lg border border-slate-200 p-3">
                <p className="text-xs font-medium text-slate-500">Licence Expiry Date</p>
                <p className="mt-1 text-sm text-slate-900">
                  {detail.licenceExpiryDate ?? "Not set"}
                </p>
              </div>
            </div>

            <div className="rounded-lg border border-slate-200 p-4">
              <div className="flex items-center justify-between gap-3">
                <div className="flex items-center gap-2">
                  <Truck className="h-4 w-4 text-slate-500" />
                  <h4 className="text-sm font-semibold text-slate-900">
                    Current Truck Assignment
                  </h4>
                </div>
                {canManage && detail.currentAssignment && (
                  <button
                    type="button"
                    disabled={releasing}
                    onClick={() => handleRelease(detail.currentAssignment!.assignmentId)}
                    className="rounded-lg border border-amber-300 bg-amber-50 px-3 py-1.5 text-xs font-medium text-amber-800 hover:bg-amber-100 disabled:opacity-60"
                  >
                    {releasing ? "Releasing..." : "Release Assignment"}
                  </button>
                )}
              </div>
              {detail.currentAssignment ? (
                <p className="mt-2 text-sm text-slate-700">
                  Assigned to{" "}
                  <span className="font-semibold text-slate-900">
                    {detail.currentAssignment.truckCode}
                  </span>{" "}
                  ({detail.currentAssignment.registrationNumber}) since{" "}
                  {new Date(detail.currentAssignment.assignedAtUtc).toLocaleString()}
                </p>
              ) : (
                <p className="mt-2 text-sm text-slate-500">
                  Not currently assigned to any truck.
                </p>
              )}
            </div>

            {error && (
              <p className="rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700">
                {error}
              </p>
            )}

            <div>
              <h4 className="mb-2 text-sm font-semibold text-slate-900">
                Assignment History ({detail.assignmentHistory.length})
              </h4>
              {detail.assignmentHistory.length === 0 ? (
                <p className="text-sm text-slate-500">No assignment records yet.</p>
              ) : (
                <div className="overflow-x-auto rounded-lg border border-slate-200">
                  <table className="w-full text-left text-xs">
                    <thead className="bg-slate-50 text-slate-500">
                      <tr>
                        <th className="px-3 py-2 font-medium">Truck</th>
                        <th className="px-3 py-2 font-medium">Assigned</th>
                        <th className="px-3 py-2 font-medium">Released</th>
                        <th className="px-3 py-2 font-medium">Status</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-slate-100">
                      {detail.assignmentHistory.map((item) => (
                        <tr key={item.id}>
                          <td className="px-3 py-2 font-medium text-slate-800">
                            {item.truckCode} ({item.registrationNumber})
                          </td>
                          <td className="px-3 py-2 text-slate-600">
                            {new Date(item.assignedAtUtc).toLocaleString()}
                          </td>
                          <td className="px-3 py-2 text-slate-600">
                            {item.releasedAtUtc
                              ? new Date(item.releasedAtUtc).toLocaleString()
                              : "–"}
                          </td>
                          <td className="px-3 py-2">
                            <span
                              className={`rounded-full px-2 py-0.5 text-[11px] font-medium ${
                                item.isActive
                                  ? "bg-blue-50 text-blue-700"
                                  : "bg-slate-100 text-slate-600"
                              }`}
                            >
                              {item.isActive ? "Active" : "Released"}
                            </span>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          </div>
        ) : null}
      </div>
    </div>
  );
}

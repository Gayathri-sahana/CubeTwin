"use client";

import { useEffect, useMemo, useState } from "react";
import { getRoutes, getRoute } from "@/lib/api/routes";
import { getTrucks } from "@/lib/api/trucks";
import type { RouteDetail, RouteSummary } from "@/lib/types/route";
import type { Truck } from "@/lib/types/truck";
import {
  getAssignableStopsForParcelIntake,
  getRoutesForTruck,
} from "@/lib/utils/parcel-route-workflow";

type Props = {
  truckId: string;
  routeId: string;
  routeStopId: string;
  onChange: (next: {
    truckId: string;
    routeId: string;
    routeStopId: string;
  }) => void;
  includeInProgressRoutes?: boolean;
  disabled?: boolean;
  disabledReason?: string | null;
  inputClass?: string;
};

const defaultInputClass =
  "w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none disabled:cursor-not-allowed disabled:bg-slate-100 disabled:text-slate-500";

export function TruckRouteStopSelector({
  truckId,
  routeId,
  routeStopId,
  onChange,
  includeInProgressRoutes = false,
  disabled = false,
  disabledReason = null,
  inputClass = defaultInputClass,
}: Props) {
  const [trucks, setTrucks] = useState<Truck[]>([]);
  const [routes, setRoutes] = useState<RouteSummary[]>([]);
  const [routeDetail, setRouteDetail] = useState<RouteDetail | null>(null);
  const [loadingFleet, setLoadingFleet] = useState(true);
  const [loadingStops, setLoadingStops] = useState(false);

  useEffect(() => {
    let active = true;
    async function load() {
      setLoadingFleet(true);
      try {
        const [truckList, routeList] = await Promise.all([
          getTrucks(),
          getRoutes(),
        ]);
        if (!active) return;
        setTrucks(truckList);
        setRoutes(routeList);
      } catch {
        // Keep empty lists if fleet endpoints fail temporarily
      } finally {
        if (active) setLoadingFleet(false);
      }
    }
    load();
    return () => {
      active = false;
    };
  }, []);

  useEffect(() => {
    let active = true;
    if (!routeId) {
      return;
    }
    async function loadDetail() {
      setLoadingStops(true);
      try {
        const detail = await getRoute(routeId);
        if (!active) return;
        setRouteDetail(detail);
      } catch {
        if (!active) return;
        setRouteDetail(null);
      } finally {
        if (active) setLoadingStops(false);
      }
    }
    loadDetail();
    return () => {
      active = false;
    };
  }, [routeId]);

  const effectiveRouteDetail = routeId ? routeDetail : null;

  const availableTrucks = useMemo(
    () => trucks.filter((t) => t.status !== "Maintenance" || t.id === truckId),
    [trucks, truckId],
  );

  const truckRoutes = useMemo(
    () => getRoutesForTruck(routes, truckId || null, includeInProgressRoutes),
    [routes, truckId, includeInProgressRoutes],
  );

  const assignableStops = useMemo(() => {
    if (!effectiveRouteDetail) return [];
    return getAssignableStopsForParcelIntake(effectiveRouteDetail.stops);
  }, [effectiveRouteDetail]);

  const selectedStop = useMemo(
    () => assignableStops.find((s) => s.id === routeStopId) ?? null,
    [assignableStops, routeStopId],
  );

  const isDisabled = disabled || loadingFleet;

  return (
    <div className="space-y-4 sm:col-span-2">
      {disabledReason && (
        <p className="rounded-lg border border-amber-200 bg-amber-50 px-3 py-2 text-xs text-amber-800">
          {disabledReason}
        </p>
      )}

      <div className="grid grid-cols-1 gap-4 sm:grid-cols-3">
        <label className="block">
          <span className="mb-1 block text-sm font-medium text-slate-700">
            Truck Assignment
          </span>
          <select
            className={inputClass}
            value={truckId}
            disabled={isDisabled}
            onChange={(e) =>
              onChange({
                truckId: e.target.value,
                routeId: "",
                routeStopId: "",
              })
            }
          >
            <option value="">
              {loadingFleet ? "Loading trucks..." : "Unassigned (No Truck)"}
            </option>
            {availableTrucks.map((t) => (
              <option key={t.id} value={t.id}>
                {t.truckCode} — {t.truckType} ({t.status})
              </option>
            ))}
          </select>
        </label>

        <label className="block">
          <span className="mb-1 block text-sm font-medium text-slate-700">
            Route Assignment
          </span>
          <select
            className={inputClass}
            value={routeId}
            disabled={isDisabled || !truckId || truckRoutes.length === 0}
            onChange={(e) =>
              onChange({
                truckId,
                routeId: e.target.value,
                routeStopId: "",
              })
            }
          >
            <option value="">
              {!truckId
                ? "Select a truck first"
                : truckRoutes.length === 0
                  ? includeInProgressRoutes
                    ? "No active routes for truck"
                    : "No Planned routes for truck"
                  : "Unassigned (No Route)"}
            </option>
            {truckRoutes.map((r) => {
              const assignedTruckCode =
                trucks.find((t) => t.id === r.truckId)?.truckCode ?? "";
              return (
                <option key={r.id} value={r.id}>
                  {r.routeCode} — {r.routeName}
                  {assignedTruckCode ? ` (${assignedTruckCode})` : ""}
                </option>
              );
            })}
          </select>
          {truckId && !loadingFleet && truckRoutes.length === 0 && (
            <span className="mt-1 block text-xs text-slate-500">
              No {includeInProgressRoutes ? "active" : "Planned"} routes
              assigned to this truck.
            </span>
          )}
        </label>

        <label className="block">
          <span className="mb-1 block text-sm font-medium text-slate-700">
            Destination / Route Stop
          </span>
          <select
            className={inputClass}
            value={routeStopId}
            disabled={
              isDisabled ||
              !routeId ||
              loadingStops ||
              assignableStops.length === 0
            }
            onChange={(e) =>
              onChange({
                truckId,
                routeId,
                routeStopId: e.target.value,
              })
            }
          >
            <option value="">
              {!routeId
                ? "Select a route first"
                : loadingStops
                  ? "Loading stops..."
                  : assignableStops.length === 0
                    ? "No open stops available"
                    : "Select stop"}
            </option>
            {assignableStops.map((s) => (
              <option key={s.id} value={s.id}>
                Stop #{s.sequenceNumber} — {s.stopName} ({s.destination})
              </option>
            ))}
          </select>
          {selectedStop && (
            <span className="mt-1 block text-xs text-slate-500">
              Derived Destination: {selectedStop.destination} (Stop #
              {selectedStop.sequenceNumber})
            </span>
          )}
        </label>
      </div>
    </div>
  );
}

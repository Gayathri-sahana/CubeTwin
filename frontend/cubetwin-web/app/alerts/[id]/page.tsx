"use client";

import Link from "next/link";
import { useParams } from "next/navigation";
import { useCallback, useEffect, useRef, useState } from "react";
import {
  AlertCircle,
  AlertTriangle,
  ArrowLeft,
  Bot,
  Check,
  CheckCircle2,
  Clock,
  Loader2,
  MapPin,
  Package,
  Play,
  RefreshCw,
  Route as RouteIcon,
  Truck as TruckIcon,
  User,
  UserCheck,
  UserPlus,
  XCircle,
} from "lucide-react";
import {
  acknowledgeAlert,
  assignAlert,
  dismissAlert,
  escalateAlert,
  getAlert,
  getAlertHistory,
  reassignAlert,
  resolveAlert,
  startAlert,
} from "@/lib/api/alerts";
import { emitNotificationsUpdated } from "@/lib/api/notifications";
import {
  alertActionLabels,
  alertStatusLabels,
  alertTypeLabels,
  isActiveAlertStatus,
  userRoleLabels,
  type AlertActivityHistory,
  type AlertDetail,
  type AssignAlertInput,
  type DismissAlertInput,
  type EscalateAlertInput,
  type ResolveAlertInput,
} from "@/lib/types/alert";
import { useAuth } from "@/components/auth/AuthProvider";
import { isSupervisorOrAdmin } from "@/lib/utils/auth-helpers";
import {
  AlertSeverityBadge,
  AlertStatusBadge,
} from "@/components/alerts/AlertBadges";
import {
  AssignAlertModal,
  DismissAlertModal,
  EscalateAlertModal,
  ResolveAlertModal,
} from "@/components/alerts/AlertActionModals";

function errorText(error: unknown, fallback: string) {
  return error instanceof Error ? error.message : fallback;
}

function formatDateTime(iso: string | null | undefined) {
  if (!iso) return "–";
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  return date.toLocaleString(undefined, {
    dateStyle: "medium",
    timeStyle: "short",
  });
}

type ActiveModal = "assign" | "reassign" | "escalate" | "resolve" | "dismiss" | null;

export default function AlertDetailsPage() {
  const { user } = useAuth();
  const canManageAlerts = isSupervisorOrAdmin(user);

  const params = useParams<{ id: string }>();
  const alertId = typeof params?.id === "string" ? params.id : "";

  const [alert, setAlert] = useState<AlertDetail | null>(null);
  const [history, setHistory] = useState<AlertActivityHistory[]>([]);
  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [loadError, setLoadError] = useState("");

  const [actionBusy, setActionBusy] = useState<string | null>(null);
  const [actionError, setActionError] = useState("");
  const [successMessage, setSuccessMessage] = useState("");
  const successTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  const [activeModal, setActiveModal] = useState<ActiveModal>(null);

  useEffect(() => {
    return () => {
      if (successTimer.current) clearTimeout(successTimer.current);
    };
  }, []);

  function showSuccess(message: string) {
    setSuccessMessage(message);
    if (successTimer.current) clearTimeout(successTimer.current);
    successTimer.current = setTimeout(() => setSuccessMessage(""), 5000);
  }

  const loadAlertData = useCallback(async () => {
    if (!alertId) return;
    try {
      const [detailData, historyData] = await Promise.all([
        getAlert(alertId),
        getAlertHistory(alertId),
      ]);
      setAlert(detailData);
      setHistory(historyData);
      setLoadError("");
    } catch (error) {
      setLoadError(errorText(error, "Could not load alert details."));
    } finally {
      setLoading(false);
      setRefreshing(false);
    }
  }, [alertId]);

  useEffect(() => {
    if (!alertId) return;
    let cancelled = false;
    Promise.all([getAlert(alertId), getAlertHistory(alertId)])
      .then(([detailData, historyData]) => {
        if (!cancelled) {
          setAlert(detailData);
          setHistory(historyData);
          setLoadError("");
        }
      })
      .catch((error) => {
        if (!cancelled) {
          setLoadError(errorText(error, "Could not load alert details."));
        }
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [alertId]);

  function handleRefresh() {
    if (loading || refreshing) return;
    setRefreshing(true);
    loadAlertData();
  }

  async function handleAcknowledge() {
    if (!alert || actionBusy) return;
    setActionBusy("acknowledge");
    setActionError("");
    try {
      await acknowledgeAlert(alert.id, {});
      await loadAlertData();
      showSuccess(`Alert ${alert.alertCode} acknowledged.`);
    } catch (error) {
      setActionError(errorText(error, "Could not acknowledge alert."));
    } finally {
      setActionBusy(null);
    }
  }

  async function handleStart() {
    if (!alert || actionBusy) return;
    setActionBusy("start");
    setActionError("");
    try {
      await startAlert(alert.id, {});
      await loadAlertData();
      showSuccess(`Started work on alert ${alert.alertCode}.`);
    } catch (error) {
      setActionError(errorText(error, "Could not start alert."));
    } finally {
      setActionBusy(null);
    }
  }

  async function handleAssignSubmit(input: AssignAlertInput) {
    if (!alert) return;
    setActionError("");
    if (activeModal === "reassign") {
      await reassignAlert(alert.id, input);
      setActiveModal(null);
      await loadAlertData();
      emitNotificationsUpdated();
      showSuccess(
        `Alert ${alert.alertCode} reassigned to ${userRoleLabels[input.assignedToRole]}.`,
      );
    } else {
      await assignAlert(alert.id, input);
      setActiveModal(null);
      await loadAlertData();
      emitNotificationsUpdated();
      showSuccess(
        `Alert ${alert.alertCode} assigned to ${userRoleLabels[input.assignedToRole]}.`,
      );
    }
  }

  async function handleEscalateSubmit(input: EscalateAlertInput) {
    if (!alert) return;
    setActionError("");
    await escalateAlert(alert.id, input);
    setActiveModal(null);
    await loadAlertData();
    emitNotificationsUpdated();
    showSuccess(`Alert ${alert.alertCode} escalated.`);
  }

  async function handleResolveSubmit(input: ResolveAlertInput) {
    if (!alert) return;
    setActionError("");
    await resolveAlert(alert.id, input);
    setActiveModal(null);
    await loadAlertData();
    emitNotificationsUpdated();
    showSuccess(`Alert ${alert.alertCode} resolved.`);
  }

  async function handleDismissSubmit(input: DismissAlertInput) {
    if (!alert) return;
    setActionError("");
    await dismissAlert(alert.id, input);
    setActiveModal(null);
    await loadAlertData();
    emitNotificationsUpdated();
    showSuccess(`Alert ${alert.alertCode} dismissed.`);
  }

  const active = alert ? isActiveAlertStatus(alert.status) : false;
  const canAcknowledge = alert?.status === "New";
  const canAssign =
    canManageAlerts &&
    (alert?.status === "New" || alert?.status === "Acknowledged");
  const canReassign =
    canManageAlerts &&
    (alert?.status === "Assigned" || alert?.status === "InProgress");
  const canStart =
    alert?.status === "New" ||
    alert?.status === "Acknowledged" ||
    alert?.status === "Assigned";
  const canEscalate = canManageAlerts && active;
  const canResolve = active;
  const canDismiss = canManageAlerts && active;

  const hasRelatedRecords = Boolean(
    alert &&
      (alert.parcelTrackingNumber ||
        alert.truckCode ||
        alert.routeCode ||
        alert.routeStopName),
  );

  // Display activity history in chronological order (oldest -> newest).
  const chronologicalHistory = [...history].sort(
    (a, b) => new Date(a.createdAt).getTime() - new Date(b.createdAt).getTime(),
  );

  return (
    <div className="mx-auto max-w-7xl space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-wrap items-center gap-3 text-xs font-medium">
          <Link
            href="/alerts/manage"
            className="inline-flex items-center gap-1.5 text-blue-600 hover:underline"
          >
            <ArrowLeft className="h-3.5 w-3.5" />
            Back to Alert Management
          </Link>
          <span className="text-slate-300">·</span>
          <Link href="/alerts" className="text-slate-600 hover:text-slate-900 hover:underline">
            Alerts Dashboard
          </Link>
        </div>
        <button
          type="button"
          onClick={handleRefresh}
          disabled={loading || refreshing}
          className="inline-flex items-center gap-2 rounded-lg border border-slate-300 bg-white px-3 py-1.5 text-xs font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
        >
          <RefreshCw
            className={`h-3.5 w-3.5 ${refreshing ? "animate-spin" : ""}`}
          />
          Refresh
        </button>
      </div>

      {successMessage && (
        <div
          role="status"
          className="flex items-center gap-2 rounded-lg border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm text-emerald-800"
        >
          <CheckCircle2 className="h-4 w-4 shrink-0" />
          {successMessage}
        </div>
      )}

      {actionError && (
        <div
          role="alert"
          className="flex items-center gap-2 rounded-lg border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-700"
        >
          <AlertCircle className="h-4 w-4 shrink-0" />
          {actionError}
        </div>
      )}

      {loading ? (
        <div className="flex min-h-64 items-center justify-center gap-2 rounded-xl border border-slate-200 bg-white text-sm text-slate-500 shadow-sm">
          <Loader2 className="h-5 w-5 animate-spin" />
          Loading alert details...
        </div>
      ) : loadError || !alert ? (
        <div
          role="alert"
          className="flex min-h-64 flex-col items-center justify-center rounded-xl border border-red-200 bg-red-50 px-6 text-center"
        >
          <AlertCircle className="h-6 w-6 text-red-500" />
          <p className="mt-2 text-sm font-medium text-red-800">
            Could not load alert details
          </p>
          <p className="mt-1 max-w-md text-sm text-red-700">
            {loadError || "Alert not found."}
          </p>
          <button
            type="button"
            onClick={() => {
              setLoading(true);
              loadAlertData();
            }}
            className="mt-4 rounded-lg border border-red-300 bg-white px-4 py-2 text-sm font-medium text-red-700 hover:bg-red-50"
          >
            Try again
          </button>
        </div>
      ) : (
        <>
          {/* Header & Actions */}
          <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
            <div className="flex flex-col gap-4 lg:flex-row lg:items-start lg:justify-between">
              <div className="min-w-0 space-y-2">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="font-mono text-xs font-semibold text-slate-500">
                    {alert.alertCode}
                  </span>
                  <AlertSeverityBadge severity={alert.severity} />
                  <AlertStatusBadge status={alert.status} />
                  {alert.escalationLevel > 0 && (
                    <span className="inline-flex items-center gap-1 rounded-full bg-amber-50 px-2 py-0.5 text-xs font-medium text-amber-700">
                      <AlertTriangle className="h-3 w-3" />
                      Escalated (L{alert.escalationLevel})
                    </span>
                  )}
                </div>
                <h1 className="text-xl font-semibold text-slate-900">
                  {alert.title}
                </h1>
                <p className="text-sm text-slate-600">{alert.message}</p>
              </div>

              {/* Action buttons (only valid transitions shown) */}
              <div className="flex shrink-0 flex-wrap items-center gap-2">
                {canAcknowledge && (
                  <button
                    type="button"
                    onClick={handleAcknowledge}
                    disabled={actionBusy !== null}
                    className="inline-flex items-center gap-1.5 rounded-lg border border-slate-300 bg-white px-3 py-2 text-xs font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
                  >
                    <Check className="h-3.5 w-3.5" />
                    {actionBusy === "acknowledge"
                      ? "Acknowledging..."
                      : "Acknowledge"}
                  </button>
                )}

                {canAssign && (
                  <button
                    type="button"
                    onClick={() => setActiveModal("assign")}
                    disabled={actionBusy !== null}
                    className="inline-flex items-center gap-1.5 rounded-lg border border-slate-300 bg-white px-3 py-2 text-xs font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
                  >
                    <UserPlus className="h-3.5 w-3.5" />
                    Assign
                  </button>
                )}

                {canReassign && (
                  <button
                    type="button"
                    onClick={() => setActiveModal("reassign")}
                    disabled={actionBusy !== null}
                    className="inline-flex items-center gap-1.5 rounded-lg border border-slate-300 bg-white px-3 py-2 text-xs font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
                  >
                    <UserCheck className="h-3.5 w-3.5" />
                    Reassign
                  </button>
                )}

                {canStart && (
                  <button
                    type="button"
                    onClick={handleStart}
                    disabled={actionBusy !== null}
                    className="inline-flex items-center gap-1.5 rounded-lg bg-blue-600 px-3 py-2 text-xs font-medium text-white hover:bg-blue-700 disabled:opacity-60"
                  >
                    <Play className="h-3.5 w-3.5" />
                    {actionBusy === "start" ? "Starting..." : "Start Work"}
                  </button>
                )}

                {canEscalate && (
                  <button
                    type="button"
                    onClick={() => setActiveModal("escalate")}
                    disabled={actionBusy !== null}
                    className="inline-flex items-center gap-1.5 rounded-lg border border-amber-300 bg-amber-50 px-3 py-2 text-xs font-medium text-amber-800 hover:bg-amber-100 disabled:opacity-60"
                  >
                    <AlertTriangle className="h-3.5 w-3.5" />
                    Escalate
                  </button>
                )}

                {canResolve && (
                  <button
                    type="button"
                    onClick={() => setActiveModal("resolve")}
                    disabled={actionBusy !== null}
                    className="inline-flex items-center gap-1.5 rounded-lg bg-emerald-600 px-3 py-2 text-xs font-medium text-white hover:bg-emerald-700 disabled:opacity-60"
                  >
                    <CheckCircle2 className="h-3.5 w-3.5" />
                    Resolve
                  </button>
                )}

                {canDismiss && (
                  <button
                    type="button"
                    onClick={() => setActiveModal("dismiss")}
                    disabled={actionBusy !== null}
                    className="inline-flex items-center gap-1.5 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-xs font-medium text-red-700 hover:bg-red-100 disabled:opacity-60"
                  >
                    <XCircle className="h-3.5 w-3.5" />
                    Dismiss
                  </button>
                )}
              </div>
            </div>

            {!active && (
              <div className="mt-4 rounded-lg border border-slate-200 bg-slate-50 px-4 py-3 text-sm text-slate-700">
                <p className="font-medium text-slate-900">
                  This alert is closed ({alertStatusLabels[alert.status]}).
                </p>
                {alert.resolutionNotes && (
                  <p className="mt-1 text-slate-600">
                    <span className="font-medium text-slate-700">
                      Resolution notes:
                    </span>{" "}
                    {alert.resolutionNotes}
                  </p>
                )}
                {alert.dismissalReason && (
                  <p className="mt-1 text-slate-600">
                    <span className="font-medium text-slate-700">
                      Dismissal reason:
                    </span>{" "}
                    {alert.dismissalReason}
                  </p>
                )}
              </div>
            )}
          </section>

          {/* Details Grid */}
          <div className="grid grid-cols-1 gap-6 lg:grid-cols-3">
            {/* Left / Main Details */}
            <div className="space-y-6 lg:col-span-2">
              <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
                <h2 className="mb-4 text-base font-semibold text-slate-900">
                  Alert Metadata
                </h2>
                <dl className="grid grid-cols-1 gap-x-6 gap-y-4 text-sm sm:grid-cols-2">
                  <div>
                    <dt className="text-xs text-slate-500">Category</dt>
                    <dd className="mt-0.5 font-medium text-slate-900">
                      {alert.category}
                    </dd>
                  </div>
                  <div>
                    <dt className="text-xs text-slate-500">Alert Type</dt>
                    <dd className="mt-0.5 font-medium text-slate-900">
                      {alertTypeLabels[alert.alertType] ?? alert.alertType}
                    </dd>
                  </div>
                  <div>
                    <dt className="text-xs text-slate-500">Created</dt>
                    <dd className="mt-0.5 font-medium text-slate-900">
                      {formatDateTime(alert.createdAt)}
                    </dd>
                  </div>
                  <div>
                    <dt className="text-xs text-slate-500">Last Updated</dt>
                    <dd className="mt-0.5 font-medium text-slate-900">
                      {formatDateTime(alert.updatedAt)}
                    </dd>
                  </div>
                  <div>
                    <dt className="text-xs text-slate-500">Escalation Level</dt>
                    <dd className="mt-0.5 font-medium text-slate-900">
                      {alert.escalationLevel > 0
                        ? `Level ${alert.escalationLevel}`
                        : "Not escalated"}
                    </dd>
                  </div>
                  {alert.lastEscalatedAt && (
                    <div>
                      <dt className="text-xs text-slate-500">Last Escalated</dt>
                      <dd className="mt-0.5 font-medium text-slate-900">
                        {formatDateTime(alert.lastEscalatedAt)}
                      </dd>
                    </div>
                  )}
                  {alert.acknowledgedAt && (
                    <div>
                      <dt className="text-xs text-slate-500">Acknowledged</dt>
                      <dd className="mt-0.5 font-medium text-slate-900">
                        {formatDateTime(alert.acknowledgedAt)}
                      </dd>
                    </div>
                  )}
                  {alert.startedAt && (
                    <div>
                      <dt className="text-xs text-slate-500">Work Started</dt>
                      <dd className="mt-0.5 font-medium text-slate-900">
                        {formatDateTime(alert.startedAt)}
                      </dd>
                    </div>
                  )}
                  {alert.resolvedAt && (
                    <div>
                      <dt className="text-xs text-slate-500">Resolved</dt>
                      <dd className="mt-0.5 font-medium text-slate-900">
                        {formatDateTime(alert.resolvedAt)}
                      </dd>
                    </div>
                  )}
                  {alert.dismissedAt && (
                    <div>
                      <dt className="text-xs text-slate-500">Dismissed</dt>
                      <dd className="mt-0.5 font-medium text-slate-900">
                        {formatDateTime(alert.dismissedAt)}
                      </dd>
                    </div>
                  )}
                </dl>
              </section>

              {/* Activity History */}
              <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
                <div className="mb-4 flex items-center justify-between">
                  <h2 className="text-base font-semibold text-slate-900">
                    Activity History
                  </h2>
                  <span className="text-xs text-slate-500">
                    {chronologicalHistory.length}{" "}
                    {chronologicalHistory.length === 1 ? "event" : "events"}
                  </span>
                </div>

                {chronologicalHistory.length === 0 ? (
                  <p className="text-sm text-slate-500">
                    No activity history recorded yet.
                  </p>
                ) : (
                  <ol className="space-y-4">
                    {chronologicalHistory.map((entry) => {
                      const isSystem =
                        !entry.actorRole && !entry.actorDisplayName;
                      const actorText = isSystem
                        ? "System"
                        : [
                            entry.actorDisplayName,
                            entry.actorRole
                              ? userRoleLabels[entry.actorRole]
                              : null,
                          ]
                            .filter(Boolean)
                            .join(" · ");

                      return (
                        <li
                          key={entry.id}
                          className="relative flex gap-3 border-l-2 border-slate-200 pl-4"
                        >
                          <div className="mt-0.5 flex h-7 w-7 shrink-0 items-center justify-center rounded-full bg-slate-100 text-slate-600">
                            {isSystem ? (
                              <Bot className="h-3.5 w-3.5" />
                            ) : (
                              <User className="h-3.5 w-3.5" />
                            )}
                          </div>
                          <div className="min-w-0 flex-1">
                            <div className="flex flex-wrap items-center justify-between gap-2">
                              <div className="flex flex-wrap items-center gap-2">
                                <span className="text-sm font-semibold text-slate-900">
                                  {alertActionLabels[entry.action] ??
                                    entry.action}
                                </span>
                                <span className="rounded-full bg-slate-100 px-2 py-0.5 text-[11px] font-medium text-slate-600">
                                  {entry.fromStatus
                                    ? `${alertStatusLabels[entry.fromStatus]} → ${alertStatusLabels[entry.toStatus]}`
                                    : alertStatusLabels[entry.toStatus]}
                                </span>
                              </div>
                              <span className="inline-flex items-center gap-1 text-xs text-slate-500">
                                <Clock className="h-3 w-3" />
                                {formatDateTime(entry.createdAt)}
                              </span>
                            </div>

                            <p className="mt-1 text-xs text-slate-600">
                              <span
                                className={`inline-block rounded px-1.5 py-0.5 text-[11px] font-medium ${
                                  isSystem
                                    ? "bg-slate-100 text-slate-600"
                                    : "bg-blue-50 text-blue-700"
                                }`}
                              >
                                {isSystem ? "System" : "Operator"}
                              </span>{" "}
                              {!isSystem && <span>{actorText}</span>}
                              {entry.targetRole && (
                                <span className="ml-2 text-slate-500">
                                  Target:{" "}
                                  <strong className="font-medium text-slate-700">
                                    {userRoleLabels[entry.targetRole]}
                                  </strong>
                                </span>
                              )}
                            </p>

                            {entry.notes && (
                              <p className="mt-1.5 rounded-lg bg-slate-50 px-3 py-2 text-xs text-slate-700">
                                {entry.notes}
                              </p>
                            )}
                          </div>
                        </li>
                      );
                    })}
                  </ol>
                )}
              </section>
            </div>

            {/* Right Sidebar Cards */}
            <div className="space-y-6">
              {/* Responsibility & Recipients */}
              <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
                <h2 className="mb-4 text-base font-semibold text-slate-900">
                  Responsibility
                </h2>

                <div className="space-y-4 text-sm">
                  <div>
                    <p className="text-xs text-slate-500">Assigned To</p>
                    {alert.assignedToRole ? (
                      <div className="mt-1">
                        <p className="font-medium text-slate-900">
                          {userRoleLabels[alert.assignedToRole]}
                        </p>
                        {alert.assignedToDisplayName && (
                          <p className="text-xs text-slate-500">
                            {alert.assignedToDisplayName}
                          </p>
                        )}
                      </div>
                    ) : (
                      <p className="mt-1 text-slate-400">Unassigned</p>
                    )}
                  </div>

                  <div>
                    <p className="text-xs text-slate-500">Recipient Roles</p>
                    {alert.recipientRoles.length === 0 ? (
                      <p className="mt-1 text-slate-400">None</p>
                    ) : (
                      <div className="mt-1.5 flex flex-wrap gap-1.5">
                        {alert.recipientRoles.map((role) => (
                          <span
                            key={role}
                            className="inline-block rounded-full border border-slate-200 bg-slate-50 px-2.5 py-0.5 text-xs font-medium text-slate-700"
                          >
                            {userRoleLabels[role]}
                          </span>
                        ))}
                      </div>
                    )}
                  </div>
                </div>
              </section>

              {/* Related Operational Records */}
              <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
                <h2 className="mb-4 text-base font-semibold text-slate-900">
                  Related Records
                </h2>

                {!hasRelatedRecords ? (
                  <p className="text-sm text-slate-500">
                    No parcel, truck, route, or stop is linked to this alert.
                  </p>
                ) : (
                  <ul className="space-y-3 text-sm">
                    {alert.parcelTrackingNumber && (
                      <li className="flex flex-col gap-1.5 rounded-lg border border-slate-100 bg-slate-50 px-3 py-2">
                        <div className="flex items-center justify-between gap-2">
                          <span className="inline-flex items-center gap-2 text-slate-600">
                            <Package className="h-4 w-4 text-blue-600" />
                            Parcel
                          </span>
                          <Link
                            href="/parcels"
                            className="font-medium text-blue-600 hover:underline"
                          >
                            {alert.parcelTrackingNumber}
                          </Link>
                        </div>
                        {alert.parcelId &&
                          alert.alertType ===
                            "ParcelDimensionVerificationRequired" && (
                            <div className="flex justify-end">
                              <Link
                                href={`/conveyor-vision/verify?id=${alert.parcelId}`}
                                className="text-xs font-medium text-indigo-600 hover:underline"
                              >
                                Verify in Conveyor Vision →
                              </Link>
                            </div>
                          )}
                        {alert.parcelId &&
                          alert.alertType ===
                            "ParcelDimensionDetectionFailed" && (
                            <div className="flex justify-end">
                              <Link
                                href={`/conveyor-vision/process?id=${alert.parcelId}`}
                                className="text-xs font-medium text-indigo-600 hover:underline"
                              >
                                Re-process in Conveyor Vision →
                              </Link>
                            </div>
                          )}
                      </li>
                    )}
                    {alert.truckCode && (
                      <li className="flex items-center justify-between gap-2 rounded-lg border border-slate-100 bg-slate-50 px-3 py-2">
                        <span className="inline-flex items-center gap-2 text-slate-600">
                          <TruckIcon className="h-4 w-4 text-blue-600" />
                          Truck
                        </span>
                        <Link
                          href="/trucks"
                          className="font-medium text-blue-600 hover:underline"
                        >
                          {alert.truckCode}
                        </Link>
                      </li>
                    )}
                    {alert.routeCode && (
                      <li className="flex items-center justify-between gap-2 rounded-lg border border-slate-100 bg-slate-50 px-3 py-2">
                        <span className="inline-flex items-center gap-2 text-slate-600">
                          <RouteIcon className="h-4 w-4 text-blue-600" />
                          Route
                        </span>
                        <Link
                          href="/routes"
                          className="font-medium text-blue-600 hover:underline"
                        >
                          {alert.routeCode}
                        </Link>
                      </li>
                    )}
                    {alert.routeStopName && (
                      <li className="flex items-center justify-between gap-2 rounded-lg border border-slate-100 bg-slate-50 px-3 py-2">
                        <span className="inline-flex items-center gap-2 text-slate-600">
                          <MapPin className="h-4 w-4 text-blue-600" />
                          Route Stop
                        </span>
                        <span className="font-medium text-slate-900">
                          {alert.routeStopName}
                        </span>
                      </li>
                    )}
                  </ul>
                )}
              </section>
            </div>
          </div>
        </>
      )}

      {canManageAlerts && alert && (activeModal === "assign" || activeModal === "reassign") && (
        <AssignAlertModal
          mode={activeModal}
          alertCode={alert.alertCode}
          initialRole={alert.assignedToRole}
          initialDisplayName={alert.assignedToDisplayName}
          onSubmit={handleAssignSubmit}
          onCancel={() => setActiveModal(null)}
        />
      )}

      {canManageAlerts && alert && activeModal === "escalate" && (
        <EscalateAlertModal
          alertCode={alert.alertCode}
          currentLevel={alert.escalationLevel}
          onSubmit={handleEscalateSubmit}
          onCancel={() => setActiveModal(null)}
        />
      )}

      {alert && activeModal === "resolve" && (
        <ResolveAlertModal
          alertCode={alert.alertCode}
          onSubmit={handleResolveSubmit}
          onCancel={() => setActiveModal(null)}
        />
      )}

      {canManageAlerts && alert && activeModal === "dismiss" && (
        <DismissAlertModal
          alertCode={alert.alertCode}
          onSubmit={handleDismissSubmit}
          onCancel={() => setActiveModal(null)}
        />
      )}
    </div>
  );
}

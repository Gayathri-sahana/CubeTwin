"use client";

import Link from "next/link";
import { useCallback, useEffect, useRef, useState } from "react";
import {
  AlertCircle,
  ArrowRight,
  Bell,
  Check,
  CheckCheck,
  CheckCircle2,
  ChevronLeft,
  ChevronRight,
  Clock,
  Loader2,
  RefreshCw,
} from "lucide-react";
import {
  emitNotificationsUpdated,
  getNotifications,
  getUnreadNotificationCount,
  markAllNotificationsRead,
  markNotificationRead,
  NOTIFICATIONS_UPDATED_EVENT,
} from "@/lib/api/notifications";
import {
  userRoleLabels,
  userRoles,
  type AlertNotification,
  type UserRole,
} from "@/lib/types/alert";
import {
  AlertSeverityBadge,
  AlertStatusBadge,
} from "@/components/alerts/AlertBadges";
import { useAuth } from "@/components/auth/AuthProvider";
import {
  getNotificationAlertHref,
  isAdmin,
  isSupervisorOrAdmin,
} from "@/lib/utils/auth-helpers";

function errorText(error: unknown, fallback: string) {
  return error instanceof Error ? error.message : fallback;
}

function formatDateTime(iso: string) {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  return date.toLocaleString(undefined, {
    dateStyle: "medium",
    timeStyle: "short",
  });
}

const PAGE_SIZE = 15;

export default function NotificationsCentrePage() {
  const { user } = useAuth();
  const canFilterByRole = isSupervisorOrAdmin(user);
  const allowedRoleFilterOptions: readonly UserRole[] = isAdmin(user)
    ? userRoles
    : canFilterByRole
      ? userRoles.filter((role) => role !== "SystemAdministrator")
      : [];

  const [notifications, setNotifications] = useState<AlertNotification[]>([]);
  const [page, setPage] = useState(1);
  const [totalCount, setTotalCount] = useState(0);
  const [totalPages, setTotalPages] = useState(0);
  const [unreadCount, setUnreadCount] = useState(0);

  const [readFilter, setReadFilter] = useState<"all" | "unread">("all");
  const [roleFilter, setRoleFilter] = useState<UserRole | "All">("All");

  const [loading, setLoading] = useState(true);
  const [refreshing, setRefreshing] = useState(false);
  const [loadError, setLoadError] = useState("");

  const [markingId, setMarkingId] = useState<string | null>(null);
  const [markingAll, setMarkingAll] = useState(false);
  const [actionError, setActionError] = useState("");
  const [successMessage, setSuccessMessage] = useState("");
  const successTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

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

  const activeRole =
    canFilterByRole &&
    roleFilter !== "All" &&
    allowedRoleFilterOptions.includes(roleFilter)
      ? roleFilter
      : undefined;

  const fetchNotifications = useCallback(async () => {
    try {
      const [pageData, countData] = await Promise.all([
        getNotifications({
          role: activeRole,
          unreadOnly: readFilter === "unread" ? true : undefined,
          page,
          pageSize: PAGE_SIZE,
        }),
        getUnreadNotificationCount(activeRole),
      ]);
      setNotifications(pageData.items);
      setTotalCount(pageData.totalCount);
      setTotalPages(pageData.totalPages);
      setUnreadCount(countData.unreadCount);
      setLoadError("");
    } catch (error) {
      setLoadError(errorText(error, "Could not load notifications."));
    } finally {
      setLoading(false);
      setRefreshing(false);
    }
  }, [activeRole, readFilter, page]);

  useEffect(() => {
    let cancelled = false;
    Promise.all([
      getNotifications({
        role: activeRole,
        unreadOnly: readFilter === "unread" ? true : undefined,
        page,
        pageSize: PAGE_SIZE,
      }),
      getUnreadNotificationCount(activeRole),
    ])
      .then(([pageData, countData]) => {
        if (!cancelled) {
          setNotifications(pageData.items);
          setTotalCount(pageData.totalCount);
          setTotalPages(pageData.totalPages);
          setUnreadCount(countData.unreadCount);
          setLoadError("");
        }
      })
      .catch((error) => {
        if (!cancelled) {
          setLoadError(errorText(error, "Could not load notifications."));
        }
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [activeRole, readFilter, page]);

  // Keep in sync when notifications are updated from the header bell or other pages.
  useEffect(() => {
    function onUpdated(event: Event) {
      const detail = (event as CustomEvent<{ source?: string }>).detail;
      if (detail?.source === "notifications-page") return;
      fetchNotifications();
    }
    window.addEventListener(NOTIFICATIONS_UPDATED_EVENT, onUpdated);
    return () => {
      window.removeEventListener(NOTIFICATIONS_UPDATED_EVENT, onUpdated);
    };
  }, [fetchNotifications]);

  function handleRefresh() {
    if (loading || refreshing) return;
    setRefreshing(true);
    fetchNotifications();
  }

  function retryLoad() {
    setLoading(true);
    fetchNotifications();
  }

  async function handleMarkRead(notification: AlertNotification) {
    if (markingId || markingAll || notification.isRead) return;
    setMarkingId(notification.id);
    setActionError("");
    try {
      await markNotificationRead(notification.id);
      await fetchNotifications();
      emitNotificationsUpdated("notifications-page");
      showSuccess(`Marked ${notification.alertCode} notification as read.`);
    } catch (error) {
      setActionError(errorText(error, "Could not mark notification as read."));
    } finally {
      setMarkingId(null);
    }
  }

  async function handleMarkAllRead() {
    if (markingAll || markingId || unreadCount === 0) return;
    setMarkingAll(true);
    setActionError("");
    try {
      const result = await markAllNotificationsRead(activeRole);
      await fetchNotifications();
      emitNotificationsUpdated("notifications-page");
      showSuccess(
        result.updatedCount === 0
          ? "No unread notifications to update."
          : `Marked ${result.updatedCount} ${result.updatedCount === 1 ? "notification" : "notifications"} as read.`,
      );
    } catch (error) {
      setActionError(
        errorText(error, "Could not mark all notifications as read."),
      );
    } finally {
      setMarkingAll(false);
    }
  }

  return (
    <div className="mx-auto max-w-7xl space-y-6">
      <section className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
        <div>
          <h1 className="text-xl font-semibold text-slate-900">
            Notifications Centre
          </h1>
          <p className="mt-1 text-sm text-slate-500">
            Review in-app operational alert notifications and jump directly to
            affected alerts.
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <button
            type="button"
            onClick={handleRefresh}
            disabled={loading || refreshing}
            className="inline-flex items-center justify-center gap-2 rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
            aria-label="Refresh notifications"
          >
            <RefreshCw
              className={`h-4 w-4 ${refreshing ? "animate-spin" : ""}`}
            />
            Refresh
          </button>
          <button
            type="button"
            onClick={handleMarkAllRead}
            disabled={loading || markingAll || markingId !== null || unreadCount === 0}
            className="inline-flex items-center justify-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700 disabled:cursor-not-allowed disabled:opacity-60"
          >
            <CheckCheck className="h-4 w-4" />
            {markingAll ? "Marking all..." : "Mark All as Read"}
          </button>
        </div>
      </section>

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

      <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
        <div className="mb-4 flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
          <div className="flex flex-wrap items-center gap-3">
            <div
              role="group"
              aria-label="Filter by read status"
              className="inline-flex rounded-lg border border-slate-200 bg-slate-50 p-1"
            >
              <button
                type="button"
                onClick={() => {
                  setReadFilter("all");
                  setPage(1);
                }}
                className={`rounded-md px-3 py-1 text-xs font-medium transition-colors ${
                  readFilter === "all"
                    ? "bg-white text-slate-900 shadow-sm"
                    : "text-slate-600 hover:text-slate-900"
                }`}
              >
                All
              </button>
              <button
                type="button"
                onClick={() => {
                  setReadFilter("unread");
                  setPage(1);
                }}
                className={`inline-flex items-center gap-1.5 rounded-md px-3 py-1 text-xs font-medium transition-colors ${
                  readFilter === "unread"
                    ? "bg-white text-slate-900 shadow-sm"
                    : "text-slate-600 hover:text-slate-900"
                }`}
              >
                Unread
                {!loading && !loadError && (
                  <span className="rounded-full bg-blue-100 px-1.5 py-0.5 text-[10px] font-semibold text-blue-700">
                    {unreadCount}
                  </span>
                )}
              </button>
            </div>

            {canFilterByRole && (
              <select
                value={
                  roleFilter !== "All" &&
                  allowedRoleFilterOptions.includes(roleFilter)
                    ? roleFilter
                    : "All"
                }
                onChange={(e) => {
                  setRoleFilter(e.target.value as UserRole | "All");
                  setPage(1);
                }}
                aria-label="Filter by recipient role"
                className="rounded-lg border border-slate-300 bg-white px-3 py-1.5 text-xs font-medium text-slate-700 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500"
              >
                <option value="All">All recipient roles</option>
                {allowedRoleFilterOptions.map((role) => (
                  <option key={role} value={role}>
                    {userRoleLabels[role]}
                  </option>
                ))}
              </select>
            )}
          </div>

          {!loading && !loadError && (
            <p className="text-xs text-slate-500">
              {totalCount}{" "}
              {totalCount === 1 ? "notification" : "notifications"}
              {readFilter === "unread" ? " unread" : ""}
            </p>
          )}
        </div>

        {loading ? (
          <div className="flex min-h-48 items-center justify-center gap-2 text-sm text-slate-500">
            <Loader2 className="h-5 w-5 animate-spin" />
            Loading notifications...
          </div>
        ) : loadError ? (
          <div
            role="alert"
            className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-red-200 bg-red-50 px-6 text-center"
          >
            <AlertCircle className="h-6 w-6 text-red-500" />
            <p className="mt-2 text-sm font-medium text-red-800">
              Could not load notifications
            </p>
            <p className="mt-1 max-w-md text-sm text-red-700">{loadError}</p>
            <button
              type="button"
              onClick={retryLoad}
              className="mt-4 rounded-lg border border-red-300 bg-white px-4 py-2 text-sm font-medium text-red-700 hover:bg-red-50"
            >
              Try again
            </button>
          </div>
        ) : notifications.length === 0 ? (
          <div className="flex min-h-48 flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 bg-slate-50 px-6 text-center">
            <Bell className="h-5 w-5 text-slate-400" />
            <p className="mt-2 text-sm font-medium text-slate-700">
              {readFilter === "unread"
                ? "No unread notifications"
                : "No notifications yet"}
            </p>
            <p className="mt-1 text-sm text-slate-500">
              {readFilter === "unread"
                ? "You are caught up on all notifications for the current filter."
                : "In-app notifications generated from alerts will appear here."}
            </p>
            {readFilter === "unread" && (
              <button
                type="button"
                onClick={() => {
                  setReadFilter("all");
                  setPage(1);
                }}
                className="mt-4 rounded-lg border border-slate-300 bg-white px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50"
              >
                Show all notifications
              </button>
            )}
          </div>
        ) : (
          <>
            <ul className="space-y-3">
              {notifications.map((n) => {
                const alertHref = getNotificationAlertHref(user, n.alertId);
                return (
                  <li
                    key={n.id}
                    className={`rounded-xl border p-4 transition-colors ${
                      n.isRead
                        ? "border-slate-200 bg-white"
                        : "border-blue-200 bg-blue-50/40"
                    }`}
                  >
                    <div className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
                      <div className="flex min-w-0 items-start gap-3">
                        <span
                          className={`mt-1.5 h-2.5 w-2.5 shrink-0 rounded-full ${
                            n.isRead ? "bg-slate-300" : "bg-blue-600"
                          }`}
                          aria-hidden="true"
                        />
                        <div className="min-w-0 space-y-1.5">
                          <div className="flex flex-wrap items-center gap-2">
                            <h2
                              className={`text-sm ${
                                n.isRead
                                  ? "font-medium text-slate-800"
                                  : "font-semibold text-slate-900"
                              }`}
                            >
                              {n.title}
                            </h2>
                            <span
                              className={`rounded-full px-2 py-0.5 text-[11px] font-medium ${
                                n.isRead
                                  ? "bg-slate-100 text-slate-500"
                                  : "bg-blue-100 text-blue-700"
                              }`}
                            >
                              {n.isRead ? "Read" : "Unread"}
                            </span>
                          </div>

                          <p className="text-sm text-slate-600">{n.message}</p>

                          <div className="flex flex-wrap items-center gap-2 pt-0.5 text-xs text-slate-500">
                            {n.alertCode &&
                              (alertHref ? (
                                <Link
                                  href={alertHref}
                                  className="font-mono font-medium text-blue-600 hover:underline"
                                >
                                  {n.alertCode}
                                </Link>
                              ) : (
                                <span className="font-mono font-medium text-slate-600">
                                  {n.alertCode}
                                </span>
                              ))}
                            <AlertSeverityBadge severity={n.alertSeverity} />
                            <AlertStatusBadge status={n.alertStatus} />
                            <span className="rounded-full border border-slate-200 bg-white px-2 py-0.5 text-[11px] font-medium text-slate-600">
                              {userRoleLabels[n.recipientRole]}
                            </span>
                            <span className="inline-flex items-center gap-1 text-slate-400">
                              <Clock className="h-3 w-3" />
                              {formatDateTime(n.createdAt)}
                            </span>
                          </div>
                        </div>
                      </div>

                      <div className="flex shrink-0 items-center gap-2 pl-5 sm:pl-0">
                        {!n.isRead && (
                          <button
                            type="button"
                            onClick={() => handleMarkRead(n)}
                            disabled={markingId !== null || markingAll}
                            className="inline-flex items-center gap-1 rounded-lg border border-blue-200 bg-white px-3 py-1.5 text-xs font-medium text-blue-700 hover:bg-blue-50 disabled:opacity-60"
                          >
                            <Check className="h-3.5 w-3.5" />
                            {markingId === n.id ? "Marking..." : "Mark Read"}
                          </button>
                        )}
                        {alertHref && (
                          <Link
                            href={alertHref}
                            className="inline-flex items-center gap-1 rounded-lg border border-slate-300 bg-white px-3 py-1.5 text-xs font-medium text-slate-700 hover:bg-slate-50"
                          >
                            View Alert
                            <ArrowRight className="h-3.5 w-3.5" />
                          </Link>
                        )}
                      </div>
                    </div>
                  </li>
                );
              })}
            </ul>

            <div className="mt-5 flex flex-col items-center justify-between gap-3 border-t border-slate-100 pt-4 sm:flex-row">
              <p className="text-xs text-slate-500">
                Showing {(page - 1) * PAGE_SIZE + 1}–
                {Math.min(page * PAGE_SIZE, totalCount)} of {totalCount}{" "}
                {totalCount === 1 ? "notification" : "notifications"}
              </p>
              <div className="flex items-center gap-2">
                <button
                  type="button"
                  onClick={() => setPage((p) => Math.max(1, p - 1))}
                  disabled={page <= 1 || loading}
                  className="inline-flex items-center gap-1 rounded-lg border border-slate-300 bg-white px-3 py-1.5 text-xs font-medium text-slate-700 hover:bg-slate-50 disabled:cursor-not-allowed disabled:opacity-50"
                >
                  <ChevronLeft className="h-3.5 w-3.5" />
                  Previous
                </button>
                <span className="text-xs font-medium text-slate-600">
                  Page {page} of {Math.max(1, totalPages)}
                </span>
                <button
                  type="button"
                  onClick={() =>
                    setPage((p) => (p < totalPages ? p + 1 : p))
                  }
                  disabled={page >= totalPages || loading}
                  className="inline-flex items-center gap-1 rounded-lg border border-slate-300 bg-white px-3 py-1.5 text-xs font-medium text-slate-700 hover:bg-slate-50 disabled:cursor-not-allowed disabled:opacity-50"
                >
                  Next
                  <ChevronRight className="h-3.5 w-3.5" />
                </button>
              </div>
            </div>
          </>
        )}
      </section>
    </div>
  );
}

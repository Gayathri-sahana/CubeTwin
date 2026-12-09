"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { useCallback, useEffect, useRef, useState } from "react";
import {
  AlertCircle,
  ArrowRight,
  Bell,
  Check,
  CheckCheck,
  Loader2,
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
  type AlertNotification,
} from "@/lib/types/alert";
import { AlertSeverityBadge } from "@/components/alerts/AlertBadges";
import { useAuth } from "@/components/auth/AuthProvider";
import { getNotificationAlertHref } from "@/lib/utils/auth-helpers";

function errorText(error: unknown, fallback: string) {
  return error instanceof Error ? error.message : fallback;
}

function formatDateTime(iso: string) {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  return date.toLocaleString(undefined, {
    dateStyle: "short",
    timeStyle: "short",
  });
}

export default function NotificationBell() {
  const pathname = usePathname();
  const { status, user } = useAuth();
  const containerRef = useRef<HTMLDivElement | null>(null);

  const [open, setOpen] = useState(false);
  const [unreadCount, setUnreadCount] = useState(0);
  const [items, setItems] = useState<AlertNotification[]>([]);
  const [loadingList, setLoadingList] = useState(false);
  const [listError, setListError] = useState("");
  const [markingId, setMarkingId] = useState<string | null>(null);
  const [markingAll, setMarkingAll] = useState(false);

  const refreshUnreadCount = useCallback(async () => {
    try {
      const data = await getUnreadNotificationCount();
      setUnreadCount(data.unreadCount);
    } catch {
      // Keep last known count if backend is temporarily unreachable.
    }
  }, []);

  const loadLatestNotifications = useCallback(async () => {
    setLoadingList(true);
    setListError("");
    try {
      const [pageData, countData] = await Promise.all([
        getNotifications({ page: 1, pageSize: 8 }),
        getUnreadNotificationCount(),
      ]);
      setItems(pageData.items);
      setUnreadCount(countData.unreadCount);
    } catch (error) {
      setListError(errorText(error, "Could not load notifications."));
    } finally {
      setLoadingList(false);
    }
  }, []);

  // Load unread count on mount and when navigating between pages (only when authenticated).
  useEffect(() => {
    if (status !== "authenticated") return;
    let cancelled = false;
    getUnreadNotificationCount()
      .then((data) => {
        if (!cancelled) setUnreadCount(data.unreadCount);
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [pathname, status]);

  // Keep unread count (and open dropdown) in sync when read or alert actions happen elsewhere in the app.
  useEffect(() => {
    function onUpdated(event: Event) {
      const detail = (event as CustomEvent<{ source?: string }>).detail;
      if (detail?.source === "notification-bell") return;
      if (open) {
        loadLatestNotifications();
      } else {
        refreshUnreadCount();
      }
    }
    window.addEventListener(NOTIFICATIONS_UPDATED_EVENT, onUpdated);
    return () => {
      window.removeEventListener(NOTIFICATIONS_UPDATED_EVENT, onUpdated);
    };
  }, [open, refreshUnreadCount, loadLatestNotifications]);

  // Close dropdown on outside click or Escape key.
  useEffect(() => {
    if (!open) return;
    function handleMouseDown(event: MouseEvent) {
      if (
        containerRef.current &&
        !containerRef.current.contains(event.target as Node)
      ) {
        setOpen(false);
      }
    }
    function handleKeyDown(event: KeyboardEvent) {
      if (event.key === "Escape") setOpen(false);
    }
    document.addEventListener("mousedown", handleMouseDown);
    document.addEventListener("keydown", handleKeyDown);
    return () => {
      document.removeEventListener("mousedown", handleMouseDown);
      document.removeEventListener("keydown", handleKeyDown);
    };
  }, [open]);

  function toggleOpen() {
    const next = !open;
    setOpen(next);
    if (next) {
      loadLatestNotifications();
    }
  }

  async function handleMarkRead(id: string) {
    if (markingId || markingAll) return;
    setMarkingId(id);
    setListError("");
    try {
      const updated = await markNotificationRead(id);
      setItems((prev) =>
        prev.map((item) => (item.id === id ? updated : item)),
      );
      await refreshUnreadCount();
      emitNotificationsUpdated("notification-bell");
    } catch (error) {
      setListError(errorText(error, "Could not mark notification as read."));
    } finally {
      setMarkingId(null);
    }
  }

  async function handleMarkAllRead() {
    if (markingAll || markingId || unreadCount === 0) return;
    setMarkingAll(true);
    setListError("");
    try {
      await markAllNotificationsRead();
      await loadLatestNotifications();
      emitNotificationsUpdated("notification-bell");
    } catch (error) {
      setListError(
        errorText(error, "Could not mark all notifications as read."),
      );
    } finally {
      setMarkingAll(false);
    }
  }

  return (
    <div ref={containerRef} className="relative">
      <button
        type="button"
        onClick={toggleOpen}
        aria-label={
          unreadCount > 0
            ? `Notifications (${unreadCount} unread)`
            : "Notifications"
        }
        aria-expanded={open}
        aria-haspopup="dialog"
        className="relative inline-flex h-9 w-9 items-center justify-center rounded-lg border border-slate-200 bg-white text-slate-600 hover:bg-slate-50 hover:text-slate-900"
      >
        <Bell className="h-4 w-4" />
        {unreadCount > 0 && (
          <span className="absolute -right-1 -top-1 flex h-4 min-w-4 items-center justify-center rounded-full bg-red-600 px-1 text-[10px] font-semibold text-white">
            {unreadCount > 99 ? "99+" : unreadCount}
          </span>
        )}
      </button>

      {open && (
        <div
          role="dialog"
          aria-label="Recent notifications"
          className="absolute right-0 z-40 mt-2 w-80 overflow-hidden rounded-xl border border-slate-200 bg-white shadow-xl sm:w-96"
        >
          <div className="flex items-center justify-between border-b border-slate-100 px-4 py-3">
            <div className="flex items-center gap-2">
              <h3 className="text-sm font-semibold text-slate-900">
                Notifications
              </h3>
              {unreadCount > 0 && (
                <span className="rounded-full bg-blue-50 px-2 py-0.5 text-[11px] font-medium text-blue-700">
                  {unreadCount} unread
                </span>
              )}
            </div>
            {unreadCount > 0 && (
              <button
                type="button"
                onClick={handleMarkAllRead}
                disabled={markingAll || markingId !== null}
                className="inline-flex items-center gap-1 text-xs font-medium text-blue-600 hover:underline disabled:opacity-60"
              >
                <CheckCheck className="h-3.5 w-3.5" />
                {markingAll ? "Marking..." : "Mark all read"}
              </button>
            )}
          </div>

          <div className="max-h-96 overflow-y-auto">
            {loadingList ? (
              <div className="flex min-h-32 items-center justify-center gap-2 text-xs text-slate-500">
                <Loader2 className="h-4 w-4 animate-spin" />
                Loading notifications...
              </div>
            ) : listError ? (
              <div
                role="alert"
                className="flex flex-col items-center justify-center px-4 py-6 text-center"
              >
                <AlertCircle className="h-5 w-5 text-red-500" />
                <p className="mt-1.5 text-xs font-medium text-red-800">
                  {listError}
                </p>
                <button
                  type="button"
                  onClick={loadLatestNotifications}
                  className="mt-2.5 rounded-md border border-red-200 bg-white px-3 py-1 text-xs font-medium text-red-700 hover:bg-red-50"
                >
                  Try again
                </button>
              </div>
            ) : items.length === 0 ? (
              <div className="flex flex-col items-center justify-center px-4 py-8 text-center">
                <Bell className="h-5 w-5 text-slate-300" />
                <p className="mt-2 text-xs font-medium text-slate-700">
                  No notifications yet
                </p>
                <p className="mt-0.5 text-xs text-slate-500">
                  Operational alert notifications will appear here.
                </p>
              </div>
            ) : (
              <ul className="divide-y divide-slate-100">
                {items.map((n) => {
                  const alertHref = getNotificationAlertHref(user, n.alertId);
                  return (
                    <li
                      key={n.id}
                      className={`px-4 py-3 ${
                        n.isRead ? "bg-white" : "bg-blue-50/50"
                      }`}
                    >
                      <div className="flex items-start justify-between gap-2">
                        <div className="flex min-w-0 items-start gap-2">
                          <span
                            className={`mt-1.5 h-2 w-2 shrink-0 rounded-full ${
                              n.isRead ? "bg-transparent" : "bg-blue-600"
                            }`}
                            aria-hidden="true"
                          />
                          <div className="min-w-0">
                            {alertHref ? (
                              <Link
                                href={alertHref}
                                onClick={() => setOpen(false)}
                                className={`block truncate text-xs hover:text-blue-600 ${
                                  n.isRead
                                    ? "font-medium text-slate-700"
                                    : "font-semibold text-slate-900"
                                }`}
                              >
                                {n.title}
                              </Link>
                            ) : (
                              <p
                                className={`truncate text-xs ${
                                  n.isRead
                                    ? "font-medium text-slate-700"
                                    : "font-semibold text-slate-900"
                                }`}
                              >
                                {n.title}
                              </p>
                            )}
                            <p className="mt-0.5 line-clamp-2 text-xs text-slate-500">
                              {n.message}
                            </p>
                            <div className="mt-1.5 flex flex-wrap items-center gap-1.5 text-[11px] text-slate-500">
                              {alertHref ? (
                                <Link
                                  href={alertHref}
                                  onClick={() => setOpen(false)}
                                  className="font-mono font-medium text-blue-600 hover:underline"
                                >
                                  {n.alertCode}
                                </Link>
                              ) : (
                                <span className="font-mono font-medium text-slate-600">
                                  {n.alertCode}
                                </span>
                              )}
                              <AlertSeverityBadge severity={n.alertSeverity} />
                              <span>· {userRoleLabels[n.recipientRole]}</span>
                            </div>
                            <p className="mt-1 text-[11px] text-slate-400">
                              {formatDateTime(n.createdAt)}
                            </p>
                          </div>
                        </div>

                        {!n.isRead && (
                          <button
                            type="button"
                            onClick={() => handleMarkRead(n.id)}
                            disabled={markingId !== null || markingAll}
                            title="Mark as read"
                            aria-label={`Mark ${n.alertCode} notification as read`}
                            className="shrink-0 rounded-md p-1 text-blue-600 hover:bg-blue-100 disabled:opacity-50"
                          >
                            <Check className="h-3.5 w-3.5" />
                          </button>
                        )}
                      </div>
                    </li>
                  );
                })}
              </ul>
            )}
          </div>

          <div className="border-t border-slate-100 bg-slate-50 px-4 py-2.5 text-right">
            <Link
              href="/notifications"
              onClick={() => setOpen(false)}
              className="inline-flex items-center gap-1 text-xs font-medium text-blue-600 hover:underline"
            >
              Open Notifications Centre
              <ArrowRight className="h-3.5 w-3.5" />
            </Link>
          </div>
        </div>
      )}
    </div>
  );
}

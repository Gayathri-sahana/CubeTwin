import type {
  AlertNotification,
  MarkAllReadResponse,
  NotificationQueryParams,
  PagedResponse,
  UnreadCountResponse,
  UserRole,
} from "@/lib/types/alert";
// Reuses the shared request helper (API base URL, error handling) from the parcels API.
import { request } from "@/lib/api/parcels";

export const NOTIFICATIONS_UPDATED_EVENT = "cubetwin:notifications-updated";

export type NotificationsUpdatedDetail = {
  source?: string;
};

export function emitNotificationsUpdated(source?: string) {
  if (typeof window !== "undefined") {
    window.dispatchEvent(
      new CustomEvent<NotificationsUpdatedDetail>(NOTIFICATIONS_UPDATED_EVENT, {
        detail: { source },
      }),
    );
  }
}

export async function getNotifications(
  params?: NotificationQueryParams,
): Promise<PagedResponse<AlertNotification>> {
  const search = new URLSearchParams();
  if (params?.role) search.set("role", params.role);
  if (params?.unreadOnly !== undefined) {
    search.set("unreadOnly", String(params.unreadOnly));
  }
  if (params?.page) search.set("page", String(params.page));
  if (params?.pageSize) search.set("pageSize", String(params.pageSize));
  const query = search.toString();
  const response = await request(`/api/notifications${query ? `?${query}` : ""}`);
  return response.json();
}

export async function getUnreadNotificationCount(
  role?: UserRole,
): Promise<UnreadCountResponse> {
  const query = role ? `?role=${encodeURIComponent(role)}` : "";
  const response = await request(`/api/notifications/unread-count${query}`);
  return response.json();
}

export async function markNotificationRead(
  id: string,
): Promise<AlertNotification> {
  const response = await request(`/api/notifications/${id}/read`, {
    method: "POST",
  });
  return response.json();
}

export async function markAllNotificationsRead(
  role?: UserRole,
): Promise<MarkAllReadResponse> {
  const query = role ? `?role=${encodeURIComponent(role)}` : "";
  const response = await request(`/api/notifications/read-all${query}`, {
    method: "POST",
  });
  return response.json();
}

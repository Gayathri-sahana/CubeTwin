import { request } from "@/lib/api/parcels";
import type {
  AdminInvitationResponse,
  AdminUserDetail,
  AppRole,
  InviteUserInput,
  PagedAdminUsers,
  UpdateUserAccountInput,
} from "@/lib/types/auth";

export async function getAdminUsers(params?: {
  role?: AppRole;
  isActive?: boolean;
  pendingInvitation?: boolean;
  search?: string;
  page?: number;
  pageSize?: number;
}): Promise<PagedAdminUsers> {
  const qs = new URLSearchParams();
  if (params?.role) qs.set("role", params.role);
  if (typeof params?.isActive === "boolean") qs.set("isActive", String(params.isActive));
  if (typeof params?.pendingInvitation === "boolean") {
    qs.set("pendingInvitation", String(params.pendingInvitation));
  }
  if (params?.search?.trim()) qs.set("search", params.search.trim());
  if (params?.page) qs.set("page", String(params.page));
  if (params?.pageSize) qs.set("pageSize", String(params.pageSize));
  const query = qs.toString();
  const response = await request(`/api/admin/users${query ? `?${query}` : ""}`);
  return response.json();
}

export async function getAdminUser(id: string): Promise<AdminUserDetail> {
  const response = await request(`/api/admin/users/${id}`);
  return response.json();
}

export async function inviteUser(input: InviteUserInput): Promise<AdminInvitationResponse> {
  const response = await request("/api/admin/users/invite", {
    method: "POST",
    body: JSON.stringify(input),
  });
  return response.json();
}

export async function resendInvitation(id: string): Promise<AdminInvitationResponse> {
  const response = await request(`/api/admin/users/${id}/resend-invite`, {
    method: "POST",
  });
  return response.json();
}

export async function revokeInvitation(id: string): Promise<AdminUserDetail> {
  const response = await request(`/api/admin/users/${id}/revoke-invite`, {
    method: "POST",
  });
  return response.json();
}

export async function updateAdminUser(
  id: string,
  input: UpdateUserAccountInput,
): Promise<AdminUserDetail> {
  const response = await request(`/api/admin/users/${id}`, {
    method: "PUT",
    body: JSON.stringify(input),
  });
  return response.json();
}

export async function activateAdminUser(id: string): Promise<AdminUserDetail> {
  const response = await request(`/api/admin/users/${id}/activate`, {
    method: "POST",
  });
  return response.json();
}

export async function deactivateAdminUser(id: string): Promise<AdminUserDetail> {
  const response = await request(`/api/admin/users/${id}/deactivate`, {
    method: "POST",
  });
  return response.json();
}

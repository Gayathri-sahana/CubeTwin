"use client";

import { useCallback, useEffect, useState, type FormEvent } from "react";
import {
  AlertCircle,
  CheckCircle2,
  Copy,
  Loader2,
  Mail,
  Pencil,
  Plus,
  RefreshCw,
  Shield,
  UserCheck,
  UserX,
  X,
} from "lucide-react";
import { useAuth } from "@/components/auth/AuthProvider";
import {
  activateAdminUser,
  deactivateAdminUser,
  getAdminUsers,
  inviteUser,
  resendInvitation,
  revokeInvitation,
  updateAdminUser,
} from "@/lib/api/admin-users";
import { getDrivers } from "@/lib/api/drivers";
import { ApiError } from "@/lib/api/parcels";
import type {
  AdminUserSummary,
  AppRole,
  OperationsDesignation,
} from "@/lib/types/auth";
import type { DriverSummary } from "@/lib/types/driver";

function errorText(err: unknown, fallback: string) {
  return err instanceof ApiError || err instanceof Error ? err.message : fallback;
}

export default function AdminUsersPage() {
  const { user: currentUser } = useAuth();

  const [users, setUsers] = useState<AdminUserSummary[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [drivers, setDrivers] = useState<DriverSummary[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [banner, setBanner] = useState("");
  const [latestInviteUrl, setLatestInviteUrl] = useState<string | null>(null);
  const [copied, setCopied] = useState(false);

  // Filters
  const [roleFilter, setRoleFilter] = useState<AppRole | "">("");
  const [search, setSearch] = useState("");

  // Invite modal state
  const [inviteOpen, setInviteOpen] = useState(false);
  const [inviteEmail, setInviteEmail] = useState("");
  const [inviteRole, setInviteRole] = useState<AppRole>("OperationsStaff");
  const [inviteDesignation, setInviteDesignation] =
    useState<OperationsDesignation>("Operator");
  const [inviteDriverId, setInviteDriverId] = useState("");
  const [inviteBusy, setInviteBusy] = useState(false);
  const [inviteError, setInviteError] = useState("");

  // Edit modal state
  const [editingUser, setEditingUser] = useState<AdminUserSummary | null>(null);
  const [editEmail, setEditEmail] = useState("");
  const [editRole, setEditRole] = useState<AppRole>("OperationsStaff");
  const [editDesignation, setEditDesignation] =
    useState<OperationsDesignation>("Operator");
  const [editDriverId, setEditDriverId] = useState("");
  const [editBusy, setEditBusy] = useState(false);
  const [editError, setEditError] = useState("");

  const [actionBusyId, setActionBusyId] = useState<string | null>(null);

  const loadData = useCallback(async () => {
    setLoading(true);
    setError("");
    try {
      const [usersPage, driverList] = await Promise.all([
        getAdminUsers({
          role: roleFilter || undefined,
          search: search.trim() || undefined,
          page: 1,
          pageSize: 100,
        }),
        getDrivers(),
      ]);
      setUsers(usersPage.items);
      setTotalCount(usersPage.totalCount);
      setDrivers(driverList);
    } catch (err) {
      setError(errorText(err, "Could not load user accounts."));
    } finally {
      setLoading(false);
    }
  }, [roleFilter, search]);

  useEffect(() => {
    let cancelled = false;
    Promise.all([
      getAdminUsers({
        role: roleFilter || undefined,
        search: search.trim() || undefined,
        page: 1,
        pageSize: 100,
      }),
      getDrivers(),
    ])
      .then(([usersPage, driverList]) => {
        if (cancelled) return;
        setUsers(usersPage.items);
        setTotalCount(usersPage.totalCount);
        setDrivers(driverList);
        setError("");
      })
      .catch((err) => {
        if (!cancelled) {
          setError(errorText(err, "Could not load user accounts."));
        }
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [roleFilter, search]);

  const linkedDriverIds = new Set(
    users.map((u) => u.driverId).filter((id): id is string => Boolean(id)),
  );

  const activeAvailableDrivers = drivers.filter(
    (d) => d.isActive && !linkedDriverIds.has(d.id),
  );

  async function handleInviteSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (inviteBusy) return;
    setInviteBusy(true);
    setInviteError("");
    try {
      const res = await inviteUser({
        email: inviteEmail.trim(),
        role: inviteRole,
        operationsDesignation:
          inviteRole === "OperationsStaff" ? inviteDesignation : null,
        driverId: inviteRole === "Driver" ? inviteDriverId || null : null,
      });
      setInviteOpen(false);
      setInviteEmail("");
      setInviteDriverId("");
      setBanner(`Invitation created for ${res.user.email}.`);
      setLatestInviteUrl(res.invitationUrl);
      setCopied(false);
      await loadData();
    } catch (err) {
      setInviteError(errorText(err, "Could not create invitation."));
    } finally {
      setInviteBusy(false);
    }
  }

  function openEdit(target: AdminUserSummary) {
    setEditingUser(target);
    setEditEmail(target.email);
    setEditRole(target.role);
    setEditDesignation(target.operationsDesignation ?? "Operator");
    setEditDriverId(target.driverId ?? "");
    setEditError("");
  }

  async function handleEditSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!editingUser || editBusy) return;
    setEditBusy(true);
    setEditError("");
    try {
      const res = await updateAdminUser(editingUser.id, {
        email: editEmail.trim(),
        role: editRole,
        operationsDesignation:
          editRole === "OperationsStaff" ? editDesignation : null,
        driverId: editRole === "Driver" ? editDriverId || null : null,
      });
      setEditingUser(null);
      setBanner(`Updated account ${res.email}.`);
      await loadData();
    } catch (err) {
      setEditError(errorText(err, "Could not update user account."));
    } finally {
      setEditBusy(false);
    }
  }

  async function handleRowAction(
    id: string,
    fn: () => Promise<void>,
  ) {
    if (actionBusyId) return;
    setActionBusyId(id);
    setError("");
    setBanner("");
    try {
      await fn();
      await loadData();
    } catch (err) {
      setError(errorText(err, "Action failed."));
    } finally {
      setActionBusyId(null);
    }
  }

  async function copyInviteLink() {
    if (!latestInviteUrl || typeof window === "undefined") return;
    const full = `${window.location.origin}${latestInviteUrl}`;
    await navigator.clipboard.writeText(full);
    setCopied(true);
  }

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h1 className="text-lg font-semibold text-slate-900">
            User Accounts & Invitations
          </h1>
          <p className="text-sm text-slate-500">
            Manage login accounts, Operations Staff designations, and fleet
            Driver account links ({totalCount} accounts).
          </p>
        </div>
        <div className="flex items-center gap-2">
          <button
            type="button"
            onClick={() => void loadData()}
            className="inline-flex items-center gap-1.5 rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50"
          >
            <RefreshCw className="h-4 w-4" />
            Refresh
          </button>
          <button
            type="button"
            onClick={() => {
              setInviteError("");
              setInviteOpen(true);
            }}
            className="inline-flex items-center gap-1.5 rounded-lg bg-blue-600 px-3.5 py-2 text-sm font-semibold text-white hover:bg-blue-700"
          >
            <Plus className="h-4 w-4" />
            Invite User
          </button>
        </div>
      </div>

      {banner && (
        <div className="rounded-xl border border-emerald-200 bg-emerald-50 p-4 text-sm text-emerald-900">
          <div className="flex items-start justify-between gap-3">
            <div className="flex items-center gap-2">
              <CheckCircle2 className="h-4 w-4 shrink-0 text-emerald-600" />
              <span>{banner}</span>
            </div>
            <button
              type="button"
              onClick={() => {
                setBanner("");
                setLatestInviteUrl(null);
              }}
              className="text-emerald-700 hover:text-emerald-900"
              aria-label="Dismiss message"
            >
              <X className="h-4 w-4" />
            </button>
          </div>
          {latestInviteUrl && (
            <div className="mt-3 flex flex-wrap items-center gap-2 rounded-lg border border-emerald-200 bg-white px-3 py-2">
              <span className="text-xs font-medium text-slate-600">
                Development invitation link (one-time copy):
              </span>
              <button
                type="button"
                onClick={() => void copyInviteLink()}
                className="inline-flex items-center gap-1.5 rounded-md bg-slate-900 px-2.5 py-1 text-xs font-medium text-white hover:bg-slate-800"
              >
                <Copy className="h-3.5 w-3.5" />
                {copied ? "Copied link" : "Copy Invite Link"}
              </button>
            </div>
          )}
        </div>
      )}

      {error && (
        <div
          role="alert"
          className="flex items-start gap-2 rounded-xl border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800"
        >
          <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-red-600" />
          <span>{error}</span>
        </div>
      )}

      <div className="flex flex-wrap items-center gap-3 rounded-xl border border-slate-200 bg-white p-4">
        <input
          type="search"
          value={search}
          onChange={(e) => setSearch(e.target.value)}
          placeholder="Search by email or driver code..."
          className="min-w-60 flex-1 rounded-lg border border-slate-300 px-3 py-2 text-sm text-slate-900 outline-none focus:border-blue-500"
        />
        <select
          value={roleFilter}
          onChange={(e) => setRoleFilter(e.target.value as AppRole | "")}
          aria-label="Filter by role"
          className="rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-700"
        >
          <option value="">All Roles</option>
          <option value="Administrator">Administrator</option>
          <option value="OperationsStaff">Operations Staff</option>
          <option value="Driver">Driver</option>
        </select>
      </div>

      <div className="overflow-x-auto rounded-xl border border-slate-200 bg-white">
        {loading ? (
          <div className="flex items-center justify-center gap-2 py-12 text-sm text-slate-500">
            <Loader2 className="h-5 w-5 animate-spin" />
            Loading accounts...
          </div>
        ) : users.length === 0 ? (
          <div className="py-12 text-center text-sm text-slate-500">
            No user accounts matched the current filters.
          </div>
        ) : (
          <table className="w-full text-left text-sm">
            <thead className="border-b border-slate-200 bg-slate-50 text-xs font-semibold uppercase text-slate-500">
              <tr>
                <th className="px-4 py-3">Account</th>
                <th className="px-4 py-3">Role / Designation</th>
                <th className="px-4 py-3">Fleet Driver</th>
                <th className="px-4 py-3">Status</th>
                <th className="px-4 py-3 text-right">Actions</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {users.map((u) => {
                const isSelf = currentUser?.id === u.id;
                const busy = actionBusyId === u.id;
                return (
                  <tr key={u.id} className="hover:bg-slate-50/70">
                    <td className="px-4 py-3">
                      <p className="font-medium text-slate-900">
                        {u.email}
                        {isSelf && (
                          <span className="ml-2 rounded-full bg-blue-50 px-2 py-0.5 text-[10px] font-semibold text-blue-700">
                            You
                          </span>
                        )}
                      </p>
                      <p className="text-xs text-slate-400">
                        {u.lastLoginAt
                          ? `Last login ${new Date(u.lastLoginAt).toLocaleString()}`
                          : "Never signed in"}
                      </p>
                    </td>
                    <td className="px-4 py-3">
                      <span className="inline-flex items-center gap-1 rounded-full bg-slate-100 px-2.5 py-0.5 text-xs font-medium text-slate-800">
                        <Shield className="h-3 w-3 text-slate-500" />
                        {u.role === "OperationsStaff"
                          ? `Operations · ${u.operationsDesignation ?? "Staff"}`
                          : u.role}
                      </span>
                    </td>
                    <td className="px-4 py-3 text-xs text-slate-600">
                      {u.driverCode ? (
                        <div>
                          <span className="font-mono font-medium text-slate-800">
                            {u.driverCode}
                          </span>{" "}
                          · {u.driverFullName}
                          {u.driverIsActive === false && (
                            <span className="ml-1.5 rounded bg-amber-100 px-1.5 py-0.5 text-[10px] font-medium text-amber-800">
                              Driver Inactive
                            </span>
                          )}
                        </div>
                      ) : (
                        <span className="text-slate-400">—</span>
                      )}
                    </td>
                    <td className="px-4 py-3">
                      <div className="flex flex-wrap gap-1.5">
                        <span
                          className={`rounded-full px-2 py-0.5 text-xs font-medium ${
                            u.isActive
                              ? "bg-emerald-50 text-emerald-700"
                              : "bg-slate-100 text-slate-600"
                          }`}
                        >
                          {u.isActive ? "Active" : "Inactive"}
                        </span>
                        {u.mustSetPassword && (
                          <span className="rounded-full bg-amber-50 px-2 py-0.5 text-xs font-medium text-amber-700">
                            Pending Invite
                          </span>
                        )}
                      </div>
                    </td>
                    <td className="px-4 py-3">
                      <div className="flex flex-wrap justify-end gap-1.5">
                        <button
                          type="button"
                          onClick={() => openEdit(u)}
                          disabled={busy}
                          className="inline-flex items-center gap-1 rounded-md border border-slate-200 px-2.5 py-1 text-xs font-medium text-slate-700 hover:bg-slate-100 disabled:opacity-50"
                        >
                          <Pencil className="h-3 w-3" />
                          Edit
                        </button>
                        {u.mustSetPassword && u.isActive && (
                          <button
                            type="button"
                            disabled={busy}
                            onClick={() =>
                              void handleRowAction(u.id, async () => {
                                const res = await resendInvitation(u.id);
                                setBanner(`Resent invitation for ${res.user.email}.`);
                                setLatestInviteUrl(res.invitationUrl);
                                setCopied(false);
                              })
                            }
                            className="inline-flex items-center gap-1 rounded-md border border-blue-200 px-2.5 py-1 text-xs font-medium text-blue-700 hover:bg-blue-50 disabled:opacity-50"
                          >
                            <Mail className="h-3 w-3" />
                            Resend
                          </button>
                        )}
                        {u.mustSetPassword && u.isActive && !isSelf && (
                          <button
                            type="button"
                            disabled={busy}
                            onClick={() =>
                              void handleRowAction(u.id, async () => {
                                await revokeInvitation(u.id);
                                setBanner(`Revoked invitation for ${u.email}.`);
                                setLatestInviteUrl(null);
                              })
                            }
                            className="inline-flex items-center gap-1 rounded-md border border-amber-200 px-2.5 py-1 text-xs font-medium text-amber-700 hover:bg-amber-50 disabled:opacity-50"
                          >
                            Revoke
                          </button>
                        )}
                        {u.isActive ? (
                          <button
                            type="button"
                            disabled={busy || isSelf}
                            title={
                              isSelf
                                ? "You cannot deactivate your own account."
                                : "Deactivate account"
                            }
                            onClick={() =>
                              void handleRowAction(u.id, async () => {
                                await deactivateAdminUser(u.id);
                                setBanner(`Deactivated ${u.email}.`);
                              })
                            }
                            className="inline-flex items-center gap-1 rounded-md border border-red-200 px-2.5 py-1 text-xs font-medium text-red-700 hover:bg-red-50 disabled:opacity-40"
                          >
                            <UserX className="h-3 w-3" />
                            Deactivate
                          </button>
                        ) : (
                          <button
                            type="button"
                            disabled={busy}
                            onClick={() =>
                              void handleRowAction(u.id, async () => {
                                await activateAdminUser(u.id);
                                setBanner(`Activated ${u.email}.`);
                              })
                            }
                            className="inline-flex items-center gap-1 rounded-md border border-emerald-200 px-2.5 py-1 text-xs font-medium text-emerald-700 hover:bg-emerald-50 disabled:opacity-50"
                          >
                            <UserCheck className="h-3 w-3" />
                            Activate
                          </button>
                        )}
                      </div>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        )}
      </div>

      {/* Invite User Modal */}
      {inviteOpen && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-slate-900/50 p-4">
          <div className="w-full max-w-md rounded-2xl bg-white p-6 shadow-xl">
            <div className="mb-4 flex items-center justify-between">
              <h2 className="text-base font-semibold text-slate-900">
                Invite New User
              </h2>
              <button
                type="button"
                onClick={() => setInviteOpen(false)}
                className="rounded-md p-1 text-slate-400 hover:bg-slate-100 hover:text-slate-700"
              >
                <X className="h-4 w-4" />
              </button>
            </div>

            {inviteError && (
              <div className="mb-4 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-xs text-red-800">
                {inviteError}
              </div>
            )}

            <form onSubmit={handleInviteSubmit} className="space-y-4">
              <div>
                <label className="mb-1 block text-xs font-medium text-slate-700">
                  Email address
                </label>
                <input
                  type="email"
                  required
                  value={inviteEmail}
                  onChange={(e) => setInviteEmail(e.target.value)}
                  className="w-full rounded-lg border border-slate-300 px-3 py-2 text-sm text-slate-900"
                />
              </div>

              <div>
                <label className="mb-1 block text-xs font-medium text-slate-700">
                  Login role
                </label>
                <select
                  value={inviteRole}
                  onChange={(e) => setInviteRole(e.target.value as AppRole)}
                  className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900"
                >
                  <option value="Administrator">Administrator</option>
                  <option value="OperationsStaff">Operations Staff</option>
                  <option value="Driver">Driver</option>
                </select>
              </div>

              {inviteRole === "OperationsStaff" && (
                <div>
                  <label className="mb-1 block text-xs font-medium text-slate-700">
                    Operations Staff designation
                  </label>
                  <select
                    value={inviteDesignation}
                    onChange={(e) =>
                      setInviteDesignation(e.target.value as OperationsDesignation)
                    }
                    className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900"
                  >
                    <option value="Supervisor">Supervisor</option>
                    <option value="Operator">Operator</option>
                  </select>
                </div>
              )}

              {inviteRole === "Driver" && (
                <div>
                  <label className="mb-1 block text-xs font-medium text-slate-700">
                    Linked active fleet Driver
                  </label>
                  <select
                    required
                    value={inviteDriverId}
                    onChange={(e) => setInviteDriverId(e.target.value)}
                    className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900"
                  >
                    <option value="">Select an active unlinked driver...</option>
                    {activeAvailableDrivers.map((d) => (
                      <option key={d.id} value={d.id}>
                        {d.driverCode} — {d.fullName}
                      </option>
                    ))}
                  </select>
                </div>
              )}

              <div className="flex justify-end gap-2 pt-2">
                <button
                  type="button"
                  onClick={() => setInviteOpen(false)}
                  className="rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50"
                >
                  Cancel
                </button>
                <button
                  type="submit"
                  disabled={inviteBusy}
                  className="inline-flex items-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-semibold text-white hover:bg-blue-700 disabled:opacity-60"
                >
                  {inviteBusy && <Loader2 className="h-4 w-4 animate-spin" />}
                  Create Invitation
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Edit User Modal */}
      {editingUser && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-slate-900/50 p-4">
          <div className="w-full max-w-md rounded-2xl bg-white p-6 shadow-xl">
            <div className="mb-4 flex items-center justify-between">
              <h2 className="text-base font-semibold text-slate-900">
                Edit User Account
              </h2>
              <button
                type="button"
                onClick={() => setEditingUser(null)}
                className="rounded-md p-1 text-slate-400 hover:bg-slate-100 hover:text-slate-700"
              >
                <X className="h-4 w-4" />
              </button>
            </div>

            {editError && (
              <div className="mb-4 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-xs text-red-800">
                {editError}
              </div>
            )}

            <form onSubmit={handleEditSubmit} className="space-y-4">
              <div>
                <label className="mb-1 block text-xs font-medium text-slate-700">
                  Email address
                </label>
                <input
                  type="email"
                  required
                  value={editEmail}
                  onChange={(e) => setEditEmail(e.target.value)}
                  className="w-full rounded-lg border border-slate-300 px-3 py-2 text-sm text-slate-900"
                />
              </div>

              <div>
                <label className="mb-1 block text-xs font-medium text-slate-700">
                  Login role
                </label>
                <select
                  value={editRole}
                  onChange={(e) => setEditRole(e.target.value as AppRole)}
                  className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900"
                >
                  <option value="Administrator">Administrator</option>
                  <option value="OperationsStaff">Operations Staff</option>
                  <option value="Driver">Driver</option>
                </select>
              </div>

              {editRole === "OperationsStaff" && (
                <div>
                  <label className="mb-1 block text-xs font-medium text-slate-700">
                    Operations Staff designation
                  </label>
                  <select
                    value={editDesignation}
                    onChange={(e) =>
                      setEditDesignation(e.target.value as OperationsDesignation)
                    }
                    className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900"
                  >
                    <option value="Supervisor">Supervisor</option>
                    <option value="Operator">Operator</option>
                  </select>
                </div>
              )}

              {editRole === "Driver" && (
                <div>
                  <label className="mb-1 block text-xs font-medium text-slate-700">
                    Linked active fleet Driver
                  </label>
                  <select
                    required
                    value={editDriverId}
                    onChange={(e) => setEditDriverId(e.target.value)}
                    className="w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900"
                  >
                    <option value="">Select an active driver...</option>
                    {drivers
                      .filter(
                        (d) =>
                          d.isActive &&
                          (!linkedDriverIds.has(d.id) ||
                            d.id === editingUser.driverId),
                      )
                      .map((d) => (
                        <option key={d.id} value={d.id}>
                          {d.driverCode} — {d.fullName}
                        </option>
                      ))}
                  </select>
                </div>
              )}

              <div className="flex justify-end gap-2 pt-2">
                <button
                  type="button"
                  onClick={() => setEditingUser(null)}
                  className="rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50"
                >
                  Cancel
                </button>
                <button
                  type="submit"
                  disabled={editBusy}
                  className="inline-flex items-center gap-2 rounded-lg bg-blue-600 px-4 py-2 text-sm font-semibold text-white hover:bg-blue-700 disabled:opacity-60"
                >
                  {editBusy && <Loader2 className="h-4 w-4 animate-spin" />}
                  Save Changes
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}

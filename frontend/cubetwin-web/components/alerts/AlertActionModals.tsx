"use client";

import { useState, type FormEvent } from "react";
import { X } from "lucide-react";
import {
  userRoleLabels,
  userRoles,
  type AssignAlertInput,
  type DismissAlertInput,
  type EscalateAlertInput,
  type ResolveAlertInput,
  type UserRole,
} from "@/lib/types/alert";

const inputClass =
  "w-full rounded-lg border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-500 focus:outline-none focus:ring-1 focus:ring-blue-500";

function errorText(error: unknown, fallback: string) {
  return error instanceof Error ? error.message : fallback;
}

export function AssignAlertModal({
  mode,
  alertCode,
  initialRole,
  initialDisplayName,
  onSubmit,
  onCancel,
}: {
  mode: "assign" | "reassign";
  alertCode: string;
  initialRole: UserRole | null;
  initialDisplayName: string | null;
  onSubmit: (input: AssignAlertInput) => Promise<void>;
  onCancel: () => void;
}) {
  const [assignedToRole, setAssignedToRole] = useState<UserRole>(
    initialRole ?? "WarehouseOperator",
  );
  const [assignedToDisplayName, setAssignedToDisplayName] = useState(
    initialDisplayName ?? "",
  );
  const [notes, setNotes] = useState("");
  const [busy, setBusy] = useState(false);
  const [fieldError, setFieldError] = useState("");
  const [serverError, setServerError] = useState("");

  async function handleSubmit(event: FormEvent) {
    event.preventDefault();
    if (busy) return;
    setFieldError("");
    setServerError("");

    if (assignedToDisplayName.trim().length > 100) {
      setFieldError("Assignee name must be 100 characters or fewer.");
      return;
    }
    if (notes.trim().length > 1000) {
      setFieldError("Notes must be 1000 characters or fewer.");
      return;
    }

    setBusy(true);
    try {
      await onSubmit({
        assignedToRole,
        assignedToDisplayName: assignedToDisplayName.trim() || undefined,
        actorRole: "OperationsSupervisor",
        notes: notes.trim() || undefined,
      });
    } catch (error) {
      setServerError(
        errorText(
          error,
          mode === "assign"
            ? "Could not assign alert."
            : "Could not reassign alert.",
        ),
      );
      setBusy(false);
    }
  }

  const title = mode === "assign" ? "Assign Alert" : "Reassign Alert";

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4">
      <div
        className="absolute inset-0 bg-slate-900/50"
        onClick={() => !busy && onCancel()}
        aria-hidden="true"
      />
      <form
        onSubmit={handleSubmit}
        noValidate
        role="dialog"
        aria-modal="true"
        aria-label={title}
        className="relative w-full max-w-md rounded-xl bg-white p-5 shadow-xl"
      >
        <div className="mb-4 flex items-center justify-between">
          <div>
            <h2 className="text-base font-semibold text-slate-900">{title}</h2>
            <p className="text-xs text-slate-500">{alertCode}</p>
          </div>
          <button
            type="button"
            onClick={onCancel}
            disabled={busy}
            className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100"
            aria-label="Close dialog"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        <div className="space-y-4">
          <label className="block">
            <span className="mb-1 block text-sm font-medium text-slate-700">
              Target Role
            </span>
            <select
              className={inputClass}
              value={assignedToRole}
              onChange={(e) => setAssignedToRole(e.target.value as UserRole)}
              disabled={busy}
            >
              {userRoles.map((role) => (
                <option key={role} value={role}>
                  {userRoleLabels[role]}
                </option>
              ))}
            </select>
          </label>

          <label className="block">
            <span className="mb-1 block text-sm font-medium text-slate-700">
              Assignee Label (optional)
            </span>
            <input
              className={inputClass}
              value={assignedToDisplayName}
              onChange={(e) => setAssignedToDisplayName(e.target.value)}
              placeholder="e.g. Hub Operator A"
              disabled={busy}
            />
          </label>

          <label className="block">
            <span className="mb-1 block text-sm font-medium text-slate-700">
              Notes (optional)
            </span>
            <textarea
              className={inputClass}
              rows={3}
              value={notes}
              onChange={(e) => setNotes(e.target.value)}
              placeholder="Add handoff context or instructions..."
              disabled={busy}
            />
          </label>
        </div>

        {fieldError && (
          <p className="mt-3 text-xs text-red-600">{fieldError}</p>
        )}
        {serverError && (
          <p
            role="alert"
            className="mt-4 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700"
          >
            {serverError}
          </p>
        )}

        <div className="mt-6 flex justify-end gap-2">
          <button
            type="button"
            onClick={onCancel}
            disabled={busy}
            className="rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
          >
            Cancel
          </button>
          <button
            type="submit"
            disabled={busy}
            className="rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700 disabled:cursor-not-allowed disabled:opacity-60"
          >
            {busy
              ? "Saving..."
              : mode === "assign"
                ? "Assign Alert"
                : "Reassign Alert"}
          </button>
        </div>
      </form>
    </div>
  );
}

export function EscalateAlertModal({
  alertCode,
  currentLevel,
  onSubmit,
  onCancel,
}: {
  alertCode: string;
  currentLevel: number;
  onSubmit: (input: EscalateAlertInput) => Promise<void>;
  onCancel: () => void;
}) {
  const [escalateToRole, setEscalateToRole] = useState<UserRole>(
    "OperationsSupervisor",
  );
  const [notes, setNotes] = useState("");
  const [busy, setBusy] = useState(false);
  const [fieldError, setFieldError] = useState("");
  const [serverError, setServerError] = useState("");

  async function handleSubmit(event: FormEvent) {
    event.preventDefault();
    if (busy) return;
    setFieldError("");
    setServerError("");

    if (notes.trim().length > 1000) {
      setFieldError("Notes must be 1000 characters or fewer.");
      return;
    }

    setBusy(true);
    try {
      await onSubmit({
        escalateToRole,
        actorRole: "OperationsSupervisor",
        notes: notes.trim() || undefined,
      });
    } catch (error) {
      setServerError(errorText(error, "Could not escalate alert."));
      setBusy(false);
    }
  }

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4">
      <div
        className="absolute inset-0 bg-slate-900/50"
        onClick={() => !busy && onCancel()}
        aria-hidden="true"
      />
      <form
        onSubmit={handleSubmit}
        noValidate
        role="dialog"
        aria-modal="true"
        aria-label="Escalate alert"
        className="relative w-full max-w-md rounded-xl bg-white p-5 shadow-xl"
      >
        <div className="mb-4 flex items-center justify-between">
          <div>
            <h2 className="text-base font-semibold text-slate-900">
              Escalate Alert
            </h2>
            <p className="text-xs text-slate-500">
              {alertCode} · Current level: {currentLevel} → Next level:{" "}
              {currentLevel + 1}
            </p>
          </div>
          <button
            type="button"
            onClick={onCancel}
            disabled={busy}
            className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100"
            aria-label="Close dialog"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        <div className="space-y-4">
          <label className="block">
            <span className="mb-1 block text-sm font-medium text-slate-700">
              Escalate To Role
            </span>
            <select
              className={inputClass}
              value={escalateToRole}
              onChange={(e) => setEscalateToRole(e.target.value as UserRole)}
              disabled={busy}
            >
              {userRoles.map((role) => (
                <option key={role} value={role}>
                  {userRoleLabels[role]}
                </option>
              ))}
            </select>
          </label>

          <label className="block">
            <span className="mb-1 block text-sm font-medium text-slate-700">
              Escalation Notes (optional)
            </span>
            <textarea
              className={inputClass}
              rows={3}
              value={notes}
              onChange={(e) => setNotes(e.target.value)}
              placeholder="Explain why this alert requires escalation..."
              disabled={busy}
            />
          </label>
        </div>

        {fieldError && (
          <p className="mt-3 text-xs text-red-600">{fieldError}</p>
        )}
        {serverError && (
          <p
            role="alert"
            className="mt-4 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700"
          >
            {serverError}
          </p>
        )}

        <div className="mt-6 flex justify-end gap-2">
          <button
            type="button"
            onClick={onCancel}
            disabled={busy}
            className="rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
          >
            Cancel
          </button>
          <button
            type="submit"
            disabled={busy}
            className="rounded-lg bg-amber-600 px-4 py-2 text-sm font-medium text-white hover:bg-amber-700 disabled:cursor-not-allowed disabled:opacity-60"
          >
            {busy ? "Escalating..." : "Escalate Alert"}
          </button>
        </div>
      </form>
    </div>
  );
}

export function ResolveAlertModal({
  alertCode,
  onSubmit,
  onCancel,
}: {
  alertCode: string;
  onSubmit: (input: ResolveAlertInput) => Promise<void>;
  onCancel: () => void;
}) {
  const [resolutionNotes, setResolutionNotes] = useState("");
  const [busy, setBusy] = useState(false);
  const [fieldError, setFieldError] = useState("");
  const [serverError, setServerError] = useState("");

  async function handleSubmit(event: FormEvent) {
    event.preventDefault();
    if (busy) return;
    setFieldError("");
    setServerError("");

    const trimmed = resolutionNotes.trim();
    if (!trimmed) {
      setFieldError("Resolution notes are required to resolve this alert.");
      return;
    }
    if (trimmed.length > 1000) {
      setFieldError("Resolution notes must be 1000 characters or fewer.");
      return;
    }

    setBusy(true);
    try {
      await onSubmit({
        resolutionNotes: trimmed,
        actorRole: "OperationsSupervisor",
      });
    } catch (error) {
      setServerError(errorText(error, "Could not resolve alert."));
      setBusy(false);
    }
  }

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4">
      <div
        className="absolute inset-0 bg-slate-900/50"
        onClick={() => !busy && onCancel()}
        aria-hidden="true"
      />
      <form
        onSubmit={handleSubmit}
        noValidate
        role="alertdialog"
        aria-modal="true"
        aria-label="Confirm resolve alert"
        className="relative w-full max-w-md rounded-xl bg-white p-5 shadow-xl"
      >
        <div className="mb-3 flex items-center justify-between">
          <h2 className="text-base font-semibold text-slate-900">
            Resolve alert?
          </h2>
          <button
            type="button"
            onClick={onCancel}
            disabled={busy}
            className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100"
            aria-label="Close dialog"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        <p className="text-sm text-slate-500">
          Resolving <span className="font-medium text-slate-700">{alertCode}</span>{" "}
          closes the alert and records your resolution notes in the activity
          history.
        </p>

        <label className="mt-4 block">
          <span className="mb-1 block text-sm font-medium text-slate-700">
            Resolution Notes <span className="text-red-600">*</span>
          </span>
          <textarea
            className={inputClass}
            rows={3}
            value={resolutionNotes}
            onChange={(e) => setResolutionNotes(e.target.value)}
            placeholder="Describe how the issue was resolved..."
            disabled={busy}
          />
          {fieldError && (
            <span className="mt-1 block text-xs text-red-600">{fieldError}</span>
          )}
        </label>

        {serverError && (
          <p
            role="alert"
            className="mt-4 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700"
          >
            {serverError}
          </p>
        )}

        <div className="mt-6 flex justify-end gap-2">
          <button
            type="button"
            onClick={onCancel}
            disabled={busy}
            className="rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
          >
            Cancel
          </button>
          <button
            type="submit"
            disabled={busy}
            className="rounded-lg bg-emerald-600 px-4 py-2 text-sm font-medium text-white hover:bg-emerald-700 disabled:cursor-not-allowed disabled:opacity-60"
          >
            {busy ? "Resolving..." : "Confirm Resolve"}
          </button>
        </div>
      </form>
    </div>
  );
}

export function DismissAlertModal({
  alertCode,
  onSubmit,
  onCancel,
}: {
  alertCode: string;
  onSubmit: (input: DismissAlertInput) => Promise<void>;
  onCancel: () => void;
}) {
  const [dismissalReason, setDismissalReason] = useState("");
  const [busy, setBusy] = useState(false);
  const [fieldError, setFieldError] = useState("");
  const [serverError, setServerError] = useState("");

  async function handleSubmit(event: FormEvent) {
    event.preventDefault();
    if (busy) return;
    setFieldError("");
    setServerError("");

    const trimmed = dismissalReason.trim();
    if (!trimmed) {
      setFieldError("A dismissal reason is required to dismiss this alert.");
      return;
    }
    if (trimmed.length > 1000) {
      setFieldError("Dismissal reason must be 1000 characters or fewer.");
      return;
    }

    setBusy(true);
    try {
      await onSubmit({
        dismissalReason: trimmed,
        actorRole: "OperationsSupervisor",
      });
    } catch (error) {
      setServerError(errorText(error, "Could not dismiss alert."));
      setBusy(false);
    }
  }

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4">
      <div
        className="absolute inset-0 bg-slate-900/50"
        onClick={() => !busy && onCancel()}
        aria-hidden="true"
      />
      <form
        onSubmit={handleSubmit}
        noValidate
        role="alertdialog"
        aria-modal="true"
        aria-label="Confirm dismiss alert"
        className="relative w-full max-w-md rounded-xl bg-white p-5 shadow-xl"
      >
        <div className="mb-3 flex items-center justify-between">
          <h2 className="text-base font-semibold text-slate-900">
            Dismiss alert?
          </h2>
          <button
            type="button"
            onClick={onCancel}
            disabled={busy}
            className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100"
            aria-label="Close dialog"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        <p className="text-sm text-slate-500">
          Dismissing <span className="font-medium text-slate-700">{alertCode}</span>{" "}
          closes it without resolution and records the reason in activity
          history.
        </p>

        <label className="mt-4 block">
          <span className="mb-1 block text-sm font-medium text-slate-700">
            Dismissal Reason <span className="text-red-600">*</span>
          </span>
          <textarea
            className={inputClass}
            rows={3}
            value={dismissalReason}
            onChange={(e) => setDismissalReason(e.target.value)}
            placeholder="Explain why this alert is being dismissed..."
            disabled={busy}
          />
          {fieldError && (
            <span className="mt-1 block text-xs text-red-600">{fieldError}</span>
          )}
        </label>

        {serverError && (
          <p
            role="alert"
            className="mt-4 rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700"
          >
            {serverError}
          </p>
        )}

        <div className="mt-6 flex justify-end gap-2">
          <button
            type="button"
            onClick={onCancel}
            disabled={busy}
            className="rounded-lg border border-slate-300 px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-60"
          >
            Cancel
          </button>
          <button
            type="submit"
            disabled={busy}
            className="rounded-lg bg-red-600 px-4 py-2 text-sm font-medium text-white hover:bg-red-700 disabled:cursor-not-allowed disabled:opacity-60"
          >
            {busy ? "Dismissing..." : "Confirm Dismiss"}
          </button>
        </div>
      </form>
    </div>
  );
}

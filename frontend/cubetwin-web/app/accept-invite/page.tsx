"use client";

import Link from "next/link";
import { useEffect, useRef, useState, type FormEvent } from "react";
import {
  AlertCircle,
  Box,
  CheckCircle2,
  Loader2,
  Lock,
} from "lucide-react";
import { acceptInvitation, validateInvitation } from "@/lib/api/auth";
import { ApiError } from "@/lib/api/parcels";
import {
  parseInvitationFragment,
  type InvitationFragmentData,
} from "@/lib/utils/auth-helpers";

type PageState = "validating" | "invalid" | "ready" | "accepted";

export default function AcceptInvitePage() {
  const [pageState, setPageState] = useState<PageState>("validating");
  const [email, setEmail] = useState("");
  const [token, setToken] = useState("");
  const [password, setPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState("");
  const parsedInviteRef = useRef<InvitationFragmentData | null>(null);

  useEffect(() => {
    // Read invitation credentials exclusively from the URL fragment (#email=...&token=...)
    // and cache them before scrubbing the fragment so React StrictMode re-runs preserve them.
    if (!parsedInviteRef.current) {
      parsedInviteRef.current = parseInvitationFragment(window.location.hash);
      if (window.location.hash) {
        window.history.replaceState(null, "", "/accept-invite");
      }
    }

    const parsed = parsedInviteRef.current;
    let cancelled = false;

    if (!parsed) {
      Promise.resolve().then(() => {
        if (cancelled) return;
        setError("This invitation link is invalid or incomplete.");
        setPageState("invalid");
      });
      return () => {
        cancelled = true;
      };
    }

    validateInvitation(parsed.email, parsed.token)
      .then((res) => {
        if (cancelled) return;
        if (res.valid) {
          setEmail(res.email);
          setToken(parsed.token);
          setPageState("ready");
        } else {
          setError("This invitation link is invalid or has expired.");
          setPageState("invalid");
        }
      })
      .catch((err) => {
        if (cancelled) return;
        setError(
          err instanceof ApiError
            ? err.message
            : "This invitation link is invalid or has expired.",
        );
        setPageState("invalid");
      });

    return () => {
      cancelled = true;
    };
  }, []);

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (submitting) return;

    if (password.length < 12) {
      setError("Password must be at least 12 characters long.");
      return;
    }
    if (password !== confirmPassword) {
      setError("Passwords do not match.");
      return;
    }

    setSubmitting(true);
    setError("");
    try {
      await acceptInvitation(email, token, password);
      parsedInviteRef.current = null;
      setPassword("");
      setConfirmPassword("");
      setToken("");
      setPageState("accepted");
    } catch (err) {
      if (err instanceof ApiError) {
        setError(err.message || "Could not complete invitation setup.");
      } else {
        setError("Could not complete invitation setup. Please try again.");
      }
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <div className="flex min-h-screen items-center justify-center bg-slate-950 px-4 py-12">
      <div className="w-full max-w-md rounded-2xl border border-slate-800 bg-white p-8 shadow-2xl">
        <div className="mb-6 flex items-center gap-3">
          <div className="flex h-11 w-11 items-center justify-center rounded-xl bg-blue-600 text-white">
            <Box className="h-6 w-6" />
          </div>
          <div>
            <h1 className="text-xl font-semibold text-slate-900">CubeTwin</h1>
            <p className="text-xs text-slate-500">Account Invitation Setup</p>
          </div>
        </div>

        {pageState === "validating" && (
          <div className="flex flex-col items-center gap-3 py-8 text-sm text-slate-600">
            <Loader2 className="h-6 w-6 animate-spin text-blue-600" />
            <span>Verifying your invitation link...</span>
          </div>
        )}

        {pageState === "invalid" && (
          <div className="space-y-4">
            <div
              role="alert"
              className="flex items-start gap-2.5 rounded-lg border border-red-200 bg-red-50 px-3.5 py-3 text-sm text-red-800"
            >
              <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-red-600" />
              <span>
                {error || "This invitation link is invalid, already used, or has expired."}
              </span>
            </div>
            <p className="text-xs text-slate-500">
              Ask your system administrator to send a fresh invitation link if
              your previous one expired.
            </p>
            <Link
              href="/login"
              className="inline-flex w-full items-center justify-center rounded-lg border border-slate-300 px-4 py-2.5 text-sm font-medium text-slate-700 hover:bg-slate-50"
            >
              Return to Sign In
            </Link>
          </div>
        )}

        {pageState === "ready" && (
          <form onSubmit={handleSubmit} className="space-y-4" noValidate>
            <p className="text-sm text-slate-600">
              Set a password for <span className="font-medium text-slate-900">{email}</span>.
              Use at least 12 characters with uppercase, lowercase, a number, and
              a symbol.
            </p>

            {error && (
              <div
                role="alert"
                className="flex items-start gap-2.5 rounded-lg border border-red-200 bg-red-50 px-3.5 py-3 text-sm text-red-800"
              >
                <AlertCircle className="mt-0.5 h-4 w-4 shrink-0 text-red-600" />
                <span>{error}</span>
              </div>
            )}

            <div>
              <label
                htmlFor="invite-password"
                className="mb-1.5 block text-sm font-medium text-slate-700"
              >
                New password
              </label>
              <div className="relative">
                <Lock className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-slate-400" />
                <input
                  id="invite-password"
                  type="password"
                  autoComplete="new-password"
                  required
                  value={password}
                  onChange={(e) => setPassword(e.target.value)}
                  disabled={submitting}
                  placeholder="Minimum 12 characters"
                  className="w-full rounded-lg border border-slate-300 py-2.5 pl-9 pr-3 text-sm text-slate-900 outline-none focus:border-blue-500 focus:ring-2 focus:ring-blue-500/20 disabled:bg-slate-50"
                />
              </div>
            </div>

            <div>
              <label
                htmlFor="invite-confirm-password"
                className="mb-1.5 block text-sm font-medium text-slate-700"
              >
                Confirm password
              </label>
              <div className="relative">
                <Lock className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-slate-400" />
                <input
                  id="invite-confirm-password"
                  type="password"
                  autoComplete="new-password"
                  required
                  value={confirmPassword}
                  onChange={(e) => setConfirmPassword(e.target.value)}
                  disabled={submitting}
                  placeholder="Re-enter your password"
                  className="w-full rounded-lg border border-slate-300 py-2.5 pl-9 pr-3 text-sm text-slate-900 outline-none focus:border-blue-500 focus:ring-2 focus:ring-blue-500/20 disabled:bg-slate-50"
                />
              </div>
            </div>

            <button
              type="submit"
              disabled={submitting}
              className="inline-flex w-full items-center justify-center gap-2 rounded-lg bg-blue-600 px-4 py-2.5 text-sm font-semibold text-white hover:bg-blue-700 disabled:opacity-60"
            >
              {submitting ? (
                <>
                  <Loader2 className="h-4 w-4 animate-spin" />
                  Setting password...
                </>
              ) : (
                "Complete Account Setup"
              )}
            </button>
          </form>
        )}

        {pageState === "accepted" && (
          <div className="space-y-4">
            <div className="flex items-start gap-2.5 rounded-lg border border-emerald-200 bg-emerald-50 px-3.5 py-3 text-sm text-emerald-800">
              <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-emerald-600" />
              <span>
                Your password has been set. You can now sign in with your email
                and new password.
              </span>
            </div>
            <Link
              href="/login"
              className="inline-flex w-full items-center justify-center rounded-lg bg-blue-600 px-4 py-2.5 text-sm font-semibold text-white hover:bg-blue-700"
            >
              Go to Sign In
            </Link>
          </div>
        )}
      </div>
    </div>
  );
}

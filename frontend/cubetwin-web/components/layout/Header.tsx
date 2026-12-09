"use client";

import { LogOut, Menu } from "lucide-react";
import { useAuth } from "@/components/auth/AuthProvider";
import NotificationBell from "@/components/notifications/NotificationBell";
import { formatRoleBadge } from "@/lib/utils/auth-helpers";

type HeaderProps = {
  title: string;
  subtitle: string;
  mode: "live-ai" | "live-db" | "sample-overview";
  onMenuClick: () => void;
};

export default function Header({
  title,
  subtitle,
  mode,
  onMenuClick,
}: HeaderProps) {
  const { user, signOut } = useAuth();

  const badge =
    mode === "live-ai"
      ? {
          classes: "border-emerald-200 bg-emerald-50 text-emerald-800",
          dot: "bg-emerald-500",
          short: "Live Mode",
          detail: " · Supabase + AI Inference",
          title:
            "Connected to Supabase PostgreSQL and pretrained AI inference service",
        }
      : mode === "live-db"
        ? {
            classes: "border-emerald-200 bg-emerald-50 text-emerald-800",
            dot: "bg-emerald-500",
            short: "Live Database",
            detail: " · Supabase PostgreSQL",
            title: "Connected to live Supabase PostgreSQL records",
          }
        : {
            classes: "border-amber-200 bg-amber-50 text-amber-800",
            dot: "bg-amber-500",
            short: "Overview Demo",
            detail: " · Sample KPIs",
            title: "Overview KPIs and charts use illustrative sample values",
          };

  return (
    <header className="sticky top-0 z-20 flex items-center justify-between gap-3 border-b border-slate-200 bg-white px-4 py-3 sm:px-6">
      <div className="flex min-w-0 items-center gap-3">
        <button
          type="button"
          onClick={onMenuClick}
          className="rounded-md p-2 text-slate-600 hover:bg-slate-100 lg:hidden"
          aria-label="Open sidebar"
        >
          <Menu className="h-5 w-5" />
        </button>
        <div className="min-w-0">
          <h2 className="truncate text-base font-semibold text-slate-900 sm:text-lg">
            {title}
          </h2>
          <p className="truncate text-xs text-slate-500 sm:text-sm">
            {subtitle}
          </p>
        </div>
      </div>

      <div className="flex shrink-0 items-center gap-2.5">
        <NotificationBell />
        <div
          className={`hidden shrink-0 items-center gap-2 rounded-full border px-3 py-1.5 text-xs font-medium xl:flex ${badge.classes}`}
          title={badge.title}
        >
          <span className={`h-2 w-2 rounded-full ${badge.dot}`} />
          <span>
            {badge.short}
            <span className="hidden 2xl:inline">{badge.detail}</span>
          </span>
        </div>
        {user && (
          <div className="flex items-center gap-2 rounded-lg border border-slate-200 bg-slate-50 px-2.5 py-1.5">
            <div className="hidden text-right sm:block">
              <p className="max-w-40 truncate text-xs font-medium text-slate-800">
                {user.email}
              </p>
              <p className="text-[10px] text-slate-500">
                {formatRoleBadge(user)}
              </p>
            </div>
            <button
              type="button"
              onClick={() => void signOut()}
              title="Sign out"
              aria-label="Sign out"
              className="inline-flex h-7 w-7 items-center justify-center rounded-md text-slate-600 hover:bg-slate-200 hover:text-slate-900"
            >
              <LogOut className="h-4 w-4" />
            </button>
          </div>
        )}
      </div>
    </header>
  );
}

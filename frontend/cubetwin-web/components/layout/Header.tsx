import { Menu } from "lucide-react";
import NotificationBell from "@/components/notifications/NotificationBell";

type HeaderProps = {
  title: string;
  subtitle: string;
  onMenuClick: () => void;
};

export default function Header({ title, subtitle, onMenuClick }: HeaderProps) {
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
          className="flex shrink-0 items-center gap-2 rounded-full border border-amber-200 bg-amber-50 px-3 py-1.5 text-xs font-medium text-amber-800"
          title="All operational data shown is simulated"
        >
          <span className="h-2 w-2 rounded-full bg-amber-500" />
          <span>
            Simulation Mode
            <span className="hidden sm:inline"> · Simulated data</span>
          </span>
        </div>
      </div>
    </header>
  );
}

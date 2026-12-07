"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import {
  AlertTriangle,
  BarChart3,
  Box,
  Boxes,
  Bot,
  Camera,
  LayoutDashboard,
  Navigation,
  Package,
  Route,
  Truck,
  Users,
  X,
  type LucideIcon,
} from "lucide-react";

type NavItem = {
  label: string;
  icon: LucideIcon;
  href?: string; // only modules that exist have a route
};

const navItems: NavItem[] = [
  { label: "Overview Dashboard", icon: LayoutDashboard, href: "/" },
  { label: "Parcel Management", icon: Package, href: "/parcels" },
  { label: "Truck Management", icon: Truck, href: "/trucks" },
  { label: "Driver Management", icon: Users, href: "/drivers" },
  { label: "Conveyor Vision", icon: Camera, href: "/conveyor-vision" },
  { label: "3D Load Planner", icon: Boxes, href: "/load-planner" },
  { label: "Fleet & Routes", icon: Route, href: "/routes" },
  { label: "Driver Dashboard", icon: Navigation, href: "/driver" },
  { label: "Alerts & Operations", icon: AlertTriangle, href: "/alerts" },
  { label: "AI Control Tower", icon: Bot, href: "/control-tower" },
  { label: "Reports & Analytics", icon: BarChart3, href: "/reports" },
];

type SidebarProps = {
  isOpen: boolean;
  onClose: () => void;
};

export default function Sidebar({ isOpen, onClose }: SidebarProps) {
  const pathname = usePathname();

  return (
    <>
      {/* Mobile overlay */}
      <div
        className={`fixed inset-0 z-30 bg-slate-900/50 transition-opacity lg:hidden ${
          isOpen ? "opacity-100" : "pointer-events-none opacity-0"
        }`}
        onClick={onClose}
        aria-hidden="true"
      />

      <aside
        className={`fixed inset-y-0 left-0 z-40 flex w-64 flex-col bg-slate-900 text-slate-300 transition-transform duration-200 lg:translate-x-0 ${
          isOpen ? "translate-x-0" : "-translate-x-full"
        }`}
        aria-label="Main navigation"
      >
        <div className="flex items-center justify-between border-b border-slate-800 px-5 py-5">
          <div className="flex items-center gap-3">
            <div className="flex h-10 w-10 items-center justify-center rounded-lg bg-blue-600 text-white">
              <Box className="h-5 w-5" />
            </div>
            <div>
              <p className="text-base font-semibold leading-tight text-white">
                CubeTwin
              </p>
              <p className="text-xs text-slate-400">Smart Hub Operations</p>
            </div>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="rounded-md p-1.5 text-slate-400 hover:bg-slate-800 hover:text-white lg:hidden"
            aria-label="Close sidebar"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        <nav className="flex-1 overflow-y-auto px-3 py-4">
          <ul className="space-y-1">
            {navItems.map(({ label, icon: Icon, href }) => {
              const isActive =
                href !== undefined &&
                (href === "/"
                  ? pathname === "/"
                  : pathname === href || pathname.startsWith(`${href}/`));
              return (
                <li key={label}>
                  {href ? (
                    <Link
                      href={href}
                      onClick={onClose}
                      aria-current={isActive ? "page" : undefined}
                      className={`flex items-center gap-3 rounded-lg px-3 py-2.5 text-sm font-medium ${
                        isActive
                          ? "bg-slate-800 text-white"
                          : "text-slate-300 hover:bg-slate-800/60 hover:text-white"
                      }`}
                    >
                      <Icon
                        className={`h-5 w-5 ${isActive ? "text-blue-400" : ""}`}
                      />
                      {label}
                    </Link>
                  ) : (
                    <button
                      type="button"
                      onClick={onClose}
                      aria-disabled="true"
                      className="flex w-full cursor-not-allowed items-center gap-3 rounded-lg px-3 py-2.5 text-left text-sm text-slate-500"
                    >
                      <Icon className="h-5 w-5 shrink-0" />
                      <span className="flex-1">{label}</span>
                      <span className="rounded-full border border-slate-700 px-2 py-0.5 text-[10px] font-medium text-slate-400">
                        Coming Soon
                      </span>
                    </button>
                  )}
                </li>
              );
            })}
          </ul>
        </nav>
      </aside>
    </>
  );
}

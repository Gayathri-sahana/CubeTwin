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
  ShieldCheck,
  Truck,
  Users,
  X,
  type LucideIcon,
} from "lucide-react";
import { useAuth } from "@/components/auth/AuthProvider";
import {
  isAdmin,
  isDriver,
  isSupervisorOrAdmin,
} from "@/lib/utils/auth-helpers";

type NavItem = {
  label: string;
  icon: LucideIcon;
  href: string;
  visible: (user: ReturnType<typeof useAuth>["user"]) => boolean;
};

const navItems: NavItem[] = [
  { label: "Overview Dashboard", icon: LayoutDashboard, href: "/", visible: (u) => Boolean(u) && !isDriver(u) },
  { label: "Parcel Management", icon: Package, href: "/parcels", visible: (u) => Boolean(u) && !isDriver(u) },
  { label: "Truck Management", icon: Truck, href: "/trucks", visible: (u) => Boolean(u) && !isDriver(u) },
  { label: "Driver Management", icon: Users, href: "/drivers", visible: (u) => Boolean(u) && !isDriver(u) },
  { label: "Conveyor Vision", icon: Camera, href: "/conveyor-vision", visible: (u) => Boolean(u) && !isDriver(u) },
  { label: "3D Load Planner", icon: Boxes, href: "/load-planner", visible: (u) => Boolean(u) && !isDriver(u) },
  { label: "Fleet & Routes", icon: Route, href: "/routes", visible: (u) => Boolean(u) && !isDriver(u) },
  { label: "Driver Dashboard", icon: Navigation, href: "/driver", visible: (u) => isDriver(u) || isSupervisorOrAdmin(u) },
  { label: "Alerts & Operations", icon: AlertTriangle, href: "/alerts", visible: (u) => Boolean(u) && !isDriver(u) },
  { label: "AI Control Tower", icon: Bot, href: "/control-tower", visible: (u) => Boolean(u) && !isDriver(u) },
  { label: "Reports & Analytics", icon: BarChart3, href: "/reports", visible: (u) => Boolean(u) && !isDriver(u) },
  { label: "User Management", icon: ShieldCheck, href: "/admin/users", visible: (u) => isAdmin(u) },
];

type SidebarProps = {
  isOpen: boolean;
  onClose: () => void;
};

export default function Sidebar({ isOpen, onClose }: SidebarProps) {
  const pathname = usePathname();
  const { user } = useAuth();
  const visibleItems = navItems.filter((item) => item.visible(user));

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
            {visibleItems.map(({ label, icon: Icon, href }) => {
              const isActive =
                href === "/"
                  ? pathname === "/"
                  : pathname === href || pathname.startsWith(`${href}/`);
              return (
                <li key={label}>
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
                </li>
              );
            })}
          </ul>
        </nav>
      </aside>
    </>
  );
}

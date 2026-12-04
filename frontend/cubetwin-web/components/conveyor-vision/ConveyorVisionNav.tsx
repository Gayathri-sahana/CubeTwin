"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import {
  Camera,
  CheckSquare,
  ClipboardList,
  LayoutGrid,
  PlusCircle,
} from "lucide-react";

const tabs = [
  { label: "Dashboard", href: "/conveyor-vision", icon: LayoutGrid },
  { label: "Register Parcel", href: "/conveyor-vision/register", icon: PlusCircle },
  { label: "Image Processing", href: "/conveyor-vision/process", icon: Camera },
  { label: "Verification", href: "/conveyor-vision/verify", icon: CheckSquare },
  { label: "Parcel Records", href: "/conveyor-vision/records", icon: ClipboardList },
];

export default function ConveyorVisionNav() {
  const pathname = usePathname();

  return (
    <nav
      aria-label="Conveyor Vision sections"
      className="flex flex-wrap gap-2 border-b border-slate-200 pb-3"
    >
      {tabs.map(({ label, href, icon: Icon }) => {
        const active =
          href === "/conveyor-vision"
            ? pathname === href
            : pathname.startsWith(href);

        return (
          <Link
            key={href}
            href={href}
            className={`inline-flex items-center gap-2 rounded-lg px-3.5 py-2 text-sm font-medium transition-colors ${
              active
                ? "bg-blue-600 text-white"
                : "border border-slate-200 bg-white text-slate-700 hover:bg-slate-50"
            }`}
          >
            <Icon className="h-4 w-4" />
            {label}
          </Link>
        );
      })}
    </nav>
  );
}

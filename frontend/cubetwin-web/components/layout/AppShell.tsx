"use client";

import { useState, type ReactNode } from "react";
import { usePathname } from "next/navigation";
import Sidebar from "./Sidebar";
import Header from "./Header";

export default function AppShell({ children }: { children: ReactNode }) {
  const [sidebarOpen, setSidebarOpen] = useState(false);
  const pathname = usePathname();
  const page = pathname.startsWith("/parcels")
    ? { title: "Parcel Management", subtitle: "Simulated Parcel Records" }
    : pathname.startsWith("/trucks")
      ? { title: "Truck Management", subtitle: "Simulated Fleet Records" }
      : pathname.startsWith("/alerts/manage")
        ? { title: "Alert Management", subtitle: "Search, Filter & Manage Alerts" }
        : pathname.startsWith("/alerts/")
          ? { title: "Alert Details", subtitle: "Lifecycle Actions & Activity History" }
          : pathname.startsWith("/alerts")
            ? { title: "Alerts & Operations", subtitle: "Simulated Operational Alerts" }
            : pathname.startsWith("/notifications")
              ? { title: "Notifications Centre", subtitle: "In-App Operational Notifications" }
              : { title: "Overview Dashboard", subtitle: "Smart Hub Logistics Operations" };

  return (
    <div className="min-h-screen bg-slate-50">
      <Sidebar isOpen={sidebarOpen} onClose={() => setSidebarOpen(false)} />
      <div className="flex min-h-screen flex-col lg:pl-64">
        <Header
          title={page.title}
          subtitle={page.subtitle}
          onMenuClick={() => setSidebarOpen(true)}
        />
        <main className="flex-1 px-4 py-6 sm:px-6">{children}</main>
      </div>
    </div>
  );
}

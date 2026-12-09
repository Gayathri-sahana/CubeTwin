"use client";

import { useState, type ReactNode } from "react";
import { usePathname } from "next/navigation";
import { Loader2 } from "lucide-react";
import { useAuth } from "@/components/auth/AuthProvider";
import Sidebar from "./Sidebar";
import Header from "./Header";

const AUTH_SHELL_BYPASS = ["/login", "/accept-invite"];

export default function AppShell({ children }: { children: ReactNode }) {
  const [sidebarOpen, setSidebarOpen] = useState(false);
  const pathname = usePathname();
  const { status } = useAuth();

  if (AUTH_SHELL_BYPASS.some((p) => pathname === p || pathname.startsWith(`${p}/`))) {
    return <>{children}</>;
  }

  if (status !== "authenticated") {
    return (
      <div className="flex min-h-screen items-center justify-center bg-slate-50 text-sm text-slate-500">
        <Loader2 className="mr-2 h-5 w-5 animate-spin text-blue-600" />
        Verifying session...
      </div>
    );
  }
  const page = pathname.startsWith("/parcels")
    ? {
        title: "Parcel Management",
        subtitle: "Supabase Parcel Records",
        mode: "live-db" as const,
      }
    : pathname.startsWith("/trucks")
      ? {
          title: "Truck Management",
          subtitle: "Supabase Fleet Records",
          mode: "live-db" as const,
        }
      : pathname === "/drivers" || pathname.startsWith("/drivers/")
        ? {
            title: "Driver Management",
            subtitle: "Driver Profiles, Licences & Truck Assignments",
            mode: "live-db" as const,
          }
      : pathname.startsWith("/conveyor-vision")
        ? {
            title: "Conveyor Vision",
            subtitle: "Parcel Registration & AI Dimensioning",
            mode: "live-ai" as const,
          }
        : pathname.startsWith("/load-planner")
          ? {
              title: "3D Load Planner",
              subtitle: "Volumetric Cargo Optimization",
              mode: "live-db" as const,
            }
          : pathname.startsWith("/routes")
            ? {
                title: "Fleet & Routes",
                subtitle: "Route Planning, Stops & Dispatch",
                mode: "live-db" as const,
              }
            : pathname.startsWith("/driver")
              ? {
                  title: "Driver Dashboard",
                  subtitle: "Mobile Delivery & Stop Updates",
                  mode: "live-db" as const,
                }
              : pathname.startsWith("/alerts/manage")
              ? {
                  title: "Alert Management",
                  subtitle: "Search, Filter & Manage Alerts",
                  mode: "live-db" as const,
                }
              : pathname.startsWith("/alerts/")
                ? {
                    title: "Alert Details",
                    subtitle: "Lifecycle Actions & Activity History",
                    mode: "live-db" as const,
                  }
                : pathname.startsWith("/alerts")
                  ? {
                      title: "Alerts & Operations",
                      subtitle: "Operational Alerts Dashboard",
                      mode: "live-db" as const,
                    }
                  : pathname.startsWith("/notifications")
                    ? {
                        title: "Notifications Centre",
                        subtitle: "In-App Operational Notifications",
                        mode: "live-db" as const,
                      }
                    : pathname.startsWith("/admin/users")
                      ? {
                          title: "User Management",
                          subtitle: "Login Accounts, Invitations & Access Control",
                          mode: "live-db" as const,
                        }
                    : pathname.startsWith("/reports")
                      ? {
                          title: "Reports & Analytics",
                          subtitle: "Operational KPIs, Utilization & Exports",
                          mode: "live-db" as const,
                        }
                    : pathname.startsWith("/control-tower")
                      ? {
                          title: "AI Control Tower",
                          subtitle: "Operational Intelligence & Exception Monitoring",
                          mode: "live-ai" as const,
                        }
                      : {
                          title: "Overview Dashboard",
                          subtitle: "Live Operational KPIs & Hub Summary",
                          mode: "live-db" as const,
                        };

  return (
    <div className="min-h-screen bg-slate-50">
      <Sidebar isOpen={sidebarOpen} onClose={() => setSidebarOpen(false)} />
      <div className="flex min-h-screen flex-col lg:pl-64">
        <Header
          title={page.title}
          subtitle={page.subtitle}
          mode={page.mode}
          onMenuClick={() => setSidebarOpen(true)}
        />
        <main className="flex-1 px-4 py-6 sm:px-6">{children}</main>
      </div>
    </div>
  );
}

import {
  AlertOctagon,
  AlertTriangle,
  Bot,
  CheckCircle2,
  ListChecks,
  ShieldAlert,
} from "lucide-react";
import type { ControlTowerOverview } from "@/lib/types/control-tower";
import { HealthStatusBadge } from "./SeverityBadge";

export default function OperationalBriefPanel({
  overview,
}: {
  overview: ControlTowerOverview;
}) {
  const brief = overview.operationalBrief;
  const isHealthy =
    brief.overallHealthStatus.toLowerCase() === "healthy" &&
    overview.totalExceptions === 0;

  return (
    <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
      <div className="flex flex-wrap items-start justify-between gap-3 border-b border-slate-100 pb-4">
        <div className="flex items-start gap-3">
          <div className="rounded-lg bg-slate-900 p-2.5 text-white">
            <Bot className="h-5 w-5" />
          </div>
          <div>
            <h2 className="text-base font-semibold text-slate-900">
              AI Operational Brief
            </h2>
            <p className="mt-0.5 text-sm text-slate-600">
              {brief.healthSummary}
            </p>
          </div>
        </div>
        <HealthStatusBadge status={brief.overallHealthStatus} />
      </div>

      {isHealthy ? (
        <div className="mt-4 flex items-center gap-3 rounded-lg border border-emerald-200 bg-emerald-50/70 p-4 text-sm text-emerald-900">
          <CheckCircle2 className="h-5 w-5 shrink-0 text-emerald-600" />
          <div>
            <p className="font-medium">All monitored operations are healthy.</p>
            {brief.recommendedPriorities.length > 0 && (
              <p className="mt-0.5 text-xs text-emerald-800">
                {brief.recommendedPriorities[0]}
              </p>
            )}
          </div>
        </div>
      ) : (
        <div className="mt-4 grid grid-cols-1 gap-4 lg:grid-cols-3">
          {/* Issues Breakdown */}
          <div className="space-y-3 lg:col-span-2">
            {brief.criticalIssues.length > 0 && (
              <div className="rounded-lg border border-red-200 bg-red-50/60 p-3.5">
                <h3 className="flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-red-800">
                  <AlertOctagon className="h-4 w-4" />
                  Critical Issues ({brief.criticalIssues.length})
                </h3>
                <ul className="mt-2 space-y-1 text-xs text-red-900">
                  {brief.criticalIssues.map((item, idx) => (
                    <li key={idx}>• {item}</li>
                  ))}
                </ul>
              </div>
            )}

            {brief.highPriorityIssues.length > 0 && (
              <div className="rounded-lg border border-orange-200 bg-orange-50/60 p-3.5">
                <h3 className="flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-orange-800">
                  <ShieldAlert className="h-4 w-4" />
                  High-Priority Issues ({brief.highPriorityIssues.length})
                </h3>
                <ul className="mt-2 space-y-1 text-xs text-orange-900">
                  {brief.highPriorityIssues.map((item, idx) => (
                    <li key={idx}>• {item}</li>
                  ))}
                </ul>
              </div>
            )}

            {brief.importantWarnings.length > 0 && (
              <div className="rounded-lg border border-amber-200 bg-amber-50/60 p-3.5">
                <h3 className="flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-amber-800">
                  <AlertTriangle className="h-4 w-4" />
                  Important Warnings ({brief.importantWarnings.length})
                </h3>
                <ul className="mt-2 space-y-1 text-xs text-amber-900">
                  {brief.importantWarnings.map((item, idx) => (
                    <li key={idx}>• {item}</li>
                  ))}
                </ul>
              </div>
            )}
          </div>

          {/* Affected Areas & Recommended Priorities */}
          <div className="space-y-4">
            <div className="rounded-lg border border-slate-200 bg-slate-50/80 p-3.5">
              <h3 className="text-xs font-semibold uppercase tracking-wide text-slate-600">
                Most Affected Areas
              </h3>
              {overview.mostAffectedAreas.length === 0 ? (
                <p className="mt-2 text-xs text-slate-500">None</p>
              ) : (
                <ul className="mt-2 space-y-1.5 text-xs font-medium text-slate-800">
                  {overview.mostAffectedAreas.map((area) => {
                    const isRouteOrAlert =
                      area.startsWith("Route") || area.startsWith("Alert");
                    return (
                      <li
                        key={area}
                        className={`rounded border px-2.5 py-1.5 ${
                          isRouteOrAlert
                            ? "border-indigo-200 bg-indigo-50/70 text-indigo-900"
                            : "border-slate-200 bg-white"
                        }`}
                      >
                        {area}
                      </li>
                    );
                  })}
                </ul>
              )}
            </div>

            <div className="rounded-lg border border-slate-200 bg-slate-50/80 p-3.5">
              <h3 className="flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-slate-600">
                <ListChecks className="h-4 w-4 text-blue-600" />
                Recommended Priorities
              </h3>
              {overview.recommendedPriorities.length === 0 ? (
                <p className="mt-2 text-xs text-slate-500">No actions required.</p>
              ) : (
                <ol className="mt-2 space-y-1.5 text-xs text-slate-700">
                  {overview.recommendedPriorities.map((p, idx) => (
                    <li key={idx} className="leading-relaxed">
                      {idx + 1}. {p}
                    </li>
                  ))}
                </ol>
              )}
            </div>
          </div>
        </div>
      )}
    </section>
  );
}

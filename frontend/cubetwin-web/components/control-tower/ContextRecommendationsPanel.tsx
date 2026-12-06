import Link from "next/link";
import {
  ArrowUpRight,
  CheckCircle2,
  Compass,
  Loader2,
  ShieldAlert,
  SlidersHorizontal,
} from "lucide-react";
import type {
  ControlTowerContextRecommendation,
  ControlTowerRecommendationsResponse,
} from "@/lib/types/control-tower";

type ContextRecommendationsPanelProps = {
  recommendations: ControlTowerRecommendationsResponse | null;
  loading?: boolean;
};

function RecommendationCard({
  item,
  urgent,
}: {
  item: ControlTowerContextRecommendation;
  urgent: boolean;
}) {
  return (
    <div
      className={`rounded-lg border p-4 ${
        urgent
          ? "border-red-200 bg-red-50/40"
          : "border-slate-200 bg-slate-50/70"
      }`}
    >
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div>
          <span
            className={`inline-block rounded-full px-2 py-0.5 text-[10px] font-semibold uppercase tracking-wide ${
              urgent
                ? "bg-red-100 text-red-800"
                : "bg-blue-100 text-blue-800"
            }`}
          >
            {item.priorityTier}
          </span>
          <h4 className="mt-1.5 text-sm font-semibold text-slate-900">
            {item.title}
          </h4>
        </div>
        <Link
          href={item.targetRoute}
          className="inline-flex shrink-0 items-center gap-1 rounded-md border border-slate-300 bg-white px-2.5 py-1 text-xs font-medium text-slate-700 hover:bg-slate-50"
        >
          {item.targetModule || "Open"}
          <ArrowUpRight className="h-3.5 w-3.5" />
        </Link>
      </div>

      <p className="mt-1.5 text-xs leading-relaxed text-slate-700">
        {item.rationale}
      </p>

      {item.actionableSteps.length > 0 && (
        <ul className="mt-2 space-y-1 text-xs text-slate-600">
          {item.actionableSteps.map((step, idx) => (
            <li key={idx}>• {step}</li>
          ))}
        </ul>
      )}

      {(item.affectedEntities.length > 0 ||
        item.relevantExceptionIds.length > 0) && (
        <div className="mt-2.5 flex flex-wrap gap-1.5 text-[11px] text-slate-500">
          {item.affectedEntities.map((ent) => (
            <span
              key={ent}
              className="rounded bg-white px-2 py-0.5 border border-slate-200 font-medium text-slate-700"
            >
              {ent}
            </span>
          ))}
          {item.relevantExceptionIds.length > 0 && (
            <span className="rounded bg-white px-2 py-0.5 border border-slate-200">
              {item.relevantExceptionIds.length} linked exception(s)
            </span>
          )}
        </div>
      )}
    </div>
  );
}

export default function ContextRecommendationsPanel({
  recommendations,
  loading = false,
}: ContextRecommendationsPanelProps) {
  const urgent = recommendations?.urgentRecommendations ?? [];
  const optimization = recommendations?.optimizationSuggestions ?? [];
  const isEmpty = urgent.length === 0 && optimization.length === 0;

  return (
    <section className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
      <div className="flex flex-wrap items-start justify-between gap-3 border-b border-slate-100 pb-4">
        <div className="flex items-start gap-3">
          <div className="rounded-lg bg-blue-600 p-2.5 text-white">
            <Compass className="h-5 w-5" />
          </div>
          <div>
            <div className="flex flex-wrap items-center gap-2">
              <h2 className="text-base font-semibold text-slate-900">
                Context-Aware Recommendations
              </h2>
              {recommendations && (
                <span className="rounded-full border border-slate-200 bg-slate-50 px-2.5 py-0.5 text-[11px] font-medium text-slate-600">
                  {recommendations.isLlmGenerated
                    ? `${recommendations.provider} · ${recommendations.model}`
                    : "Deterministic Advisory"}
                </span>
              )}
            </div>
            <p className="mt-0.5 text-xs text-slate-500">
              Constraint-aware advisory actions split into urgent resolutions
              and general optimizations (advisory only — not auto-executed).
            </p>
          </div>
        </div>
      </div>

      {loading && !recommendations ? (
        <div className="mt-4 flex items-center gap-2 text-sm text-slate-500">
          <Loader2 className="h-4 w-4 animate-spin text-blue-600" />
          Building context-aware recommendations...
        </div>
      ) : isEmpty ? (
        <div className="mt-4 flex items-center gap-2.5 rounded-lg border border-emerald-200 bg-emerald-50/70 p-4 text-sm text-emerald-900">
          <CheckCircle2 className="h-5 w-5 shrink-0 text-emerald-600" />
          <span>No urgent or optimization recommendations at this time.</span>
        </div>
      ) : (
        <div className="mt-4 grid grid-cols-1 gap-5 lg:grid-cols-2">
          <div>
            <h3 className="mb-2.5 flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-red-700">
              <ShieldAlert className="h-4 w-4" />
              Urgent Actions ({urgent.length})
            </h3>
            {urgent.length === 0 ? (
              <p className="rounded-lg border border-dashed border-slate-200 p-4 text-xs text-slate-500">
                No urgent actions required.
              </p>
            ) : (
              <div className="space-y-3">
                {urgent.map((item) => (
                  <RecommendationCard key={item.id} item={item} urgent />
                ))}
              </div>
            )}
          </div>

          <div>
            <h3 className="mb-2.5 flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-blue-700">
              <SlidersHorizontal className="h-4 w-4" />
              Optimization Suggestions ({optimization.length})
            </h3>
            {optimization.length === 0 ? (
              <p className="rounded-lg border border-dashed border-slate-200 p-4 text-xs text-slate-500">
                No optimization suggestions right now.
              </p>
            ) : (
              <div className="space-y-3">
                {optimization.map((item) => (
                  <RecommendationCard
                    key={item.id}
                    item={item}
                    urgent={false}
                  />
                ))}
              </div>
            )}
          </div>
        </div>
      )}
    </section>
  );
}

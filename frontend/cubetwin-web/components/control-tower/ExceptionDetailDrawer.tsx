"use client";

import { useState } from "react";
import Link from "next/link";
import {
  ArrowUpRight,
  Clock,
  Info,
  Layers,
  Loader2,
  Sparkles,
  X,
} from "lucide-react";
import { explainControlTowerException } from "@/lib/api/control-tower";
import type {
  ControlTowerException,
  ControlTowerExplainExceptionResponse,
} from "@/lib/types/control-tower";
import {
  formatEntityTypeLabel,
  parseCorrelatedAlertTags,
} from "@/lib/utils/control-tower-filters";
import { EntityTypeBadge, SeverityBadge } from "./SeverityBadge";

function formatUtc(iso: string): string {
  const date = new Date(iso);
  return Number.isNaN(date.getTime()) ? iso : date.toLocaleString();
}

export default function ExceptionDetailDrawer({
  exception,
  loadingDetail,
  canExplainWithAi = true,
  onClose,
}: {
  exception: ControlTowerException | null;
  loadingDetail?: boolean;
  canExplainWithAi?: boolean;
  onClose: () => void;
}) {
  const [aiExplanation, setAiExplanation] =
    useState<ControlTowerExplainExceptionResponse | null>(null);
  const [explainedId, setExplainedId] = useState<string | null>(null);
  const [explaining, setExplaining] = useState(false);
  const [explainError, setExplainError] = useState("");

  if (!exception) return null;

  const activeExplanation =
    explainedId === exception.id ? aiExplanation : null;
  const correlatedAlerts = parseCorrelatedAlertTags(exception.rootCause);

  async function handleExplain() {
    if (!canExplainWithAi || !exception || explaining) return;
    setExplaining(true);
    setExplainError("");
    try {
      const res = await explainControlTowerException(exception.id);
      setAiExplanation(res);
      setExplainedId(exception.id);
    } catch (err) {
      setExplainError(
        err instanceof Error
          ? err.message
          : "Could not generate AI explanation for this exception.",
      );
    } finally {
      setExplaining(false);
    }
  }

  return (
    <div className="fixed inset-0 z-50 flex justify-end">
      <div
        className="absolute inset-0 bg-slate-900/50"
        onClick={onClose}
        aria-hidden="true"
      />
      <aside
        role="dialog"
        aria-modal="true"
        aria-label="Exception details"
        className="relative h-full w-full max-w-lg overflow-y-auto bg-white p-6 shadow-xl"
      >
        <div className="mb-5 flex items-start justify-between gap-4 border-b border-slate-100 pb-4">
          <div className="min-w-0">
            <div className="flex flex-wrap items-center gap-2">
              <SeverityBadge severity={exception.severity} />
              <EntityTypeBadge entityType={exception.entityType} />
              <span className="rounded bg-slate-100 px-2 py-0.5 font-mono text-[11px] font-medium text-slate-700">
                {exception.ruleCode}
              </span>
            </div>
            <h2 className="mt-2 truncate text-lg font-semibold text-slate-900">
              {exception.entityDisplayName}
            </h2>
            <p className="text-xs text-slate-500">
              {formatEntityTypeLabel(exception.entityType)} · {exception.category}
            </p>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="rounded-md p-1.5 text-slate-500 hover:bg-slate-100"
            aria-label="Close exception details"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        {loadingDetail && (
          <p className="mb-3 text-xs text-blue-600">
            Refreshing latest exception detail...
          </p>
        )}

        <div className="space-y-5">
          <div>
            <h3 className="text-xs font-semibold uppercase tracking-wide text-slate-500">
              Exception Summary
            </h3>
            <p className="mt-1.5 text-sm font-medium text-slate-900">
              {exception.summary}
            </p>
          </div>

          <div className="rounded-lg border border-slate-200 bg-slate-50 p-4">
            <h3 className="text-xs font-semibold uppercase tracking-wide text-slate-600">
              Root Cause
            </h3>
            <p className="mt-1.5 text-sm leading-relaxed text-slate-800">
              {exception.rootCause}
            </p>
          </div>

          {correlatedAlerts.length > 0 && (
            <div className="rounded-lg border border-rose-200 bg-rose-50/50 p-4">
              <div className="flex items-center justify-between gap-2">
                <h3 className="text-xs font-semibold uppercase tracking-wide text-rose-900">
                  {exception.entityType === "Alert"
                    ? "Alert Details"
                    : `Correlated Active Alerts (${correlatedAlerts.length})`}
                </h3>
                <Link
                  href={
                    exception.entityType === "Alert"
                      ? `/alerts/${exception.entityId}`
                      : "/alerts"
                  }
                  className="inline-flex items-center gap-1 text-xs font-medium text-rose-700 hover:underline"
                >
                  Open Alerts
                  <ArrowUpRight className="h-3.5 w-3.5" />
                </Link>
              </div>
              <div className="mt-2 space-y-2">
                {correlatedAlerts.map((alert) => (
                  <div
                    key={alert.alertCode}
                    className="flex flex-wrap items-center justify-between gap-2 rounded-md border border-rose-200 bg-white px-3 py-2 text-xs"
                  >
                    <div>
                      <span className="font-mono font-semibold text-slate-900">
                        {alert.alertCode}
                      </span>
                      <span className="ml-2 text-slate-600">
                        {alert.categoryAndType}
                      </span>
                    </div>
                    <div className="flex items-center gap-1.5">
                      <span className="rounded bg-rose-100 px-1.5 py-0.5 font-medium text-rose-800">
                        {alert.severity}
                      </span>
                      <span className="rounded bg-slate-100 px-1.5 py-0.5 font-medium text-slate-700">
                        {alert.status}
                      </span>
                    </div>
                  </div>
                ))}
              </div>
            </div>
          )}

          <div className="rounded-lg border border-amber-200 bg-amber-50/50 p-4">
            <h3 className="flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-amber-900">
              <Info className="h-3.5 w-3.5" />
              Impact Assessment
            </h3>
            <p className="mt-1.5 text-sm leading-relaxed text-slate-800">
              {exception.impactAssessment}
            </p>
          </div>

          {/* Explain Exception with AI (Administrator and Supervisor only) */}
          {canExplainWithAi && (
            <div className="rounded-lg border border-indigo-200 bg-indigo-50/40 p-4">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <h3 className="flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-indigo-900">
                <Sparkles className="h-3.5 w-3.5 text-indigo-600" />
                AI Deep Explanation
              </h3>
              <button
                type="button"
                onClick={() => void handleExplain()}
                disabled={explaining}
                className="inline-flex items-center gap-1.5 rounded-md bg-indigo-600 px-3 py-1.5 text-xs font-medium text-white hover:bg-indigo-700 disabled:opacity-60"
              >
                {explaining ? (
                  <>
                    <Loader2 className="h-3.5 w-3.5 animate-spin" />
                    Explaining...
                  </>
                ) : (
                  <>
                    <Sparkles className="h-3.5 w-3.5" />
                    {activeExplanation ? "Refresh AI Explain" : "Explain with AI"}
                  </>
                )}
              </button>
            </div>

            {explainError && (
              <p className="mt-2 text-xs text-red-700" role="alert">
                {explainError}
              </p>
            )}

            {activeExplanation ? (
              <div className="mt-3 space-y-3 text-xs">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="rounded-full border border-indigo-200 bg-white px-2.5 py-0.5 font-medium text-indigo-700">
                    {activeExplanation.isLlmGenerated
                      ? `AI-Generated (${activeExplanation.model})`
                      : "Deterministic Fallback"}
                  </span>
                  <span className="rounded-full border border-slate-200 bg-white px-2.5 py-0.5 font-medium text-slate-700">
                    Urgency: {activeExplanation.urgency}
                  </span>
                </div>

                <div>
                  <p className="font-semibold text-slate-800">Root Cause Analysis</p>
                  <p className="mt-0.5 leading-relaxed text-slate-700">
                    {activeExplanation.rootCauseAnalysis}
                  </p>
                </div>

                <div>
                  <p className="font-semibold text-slate-800">Operational Impact</p>
                  <p className="mt-0.5 leading-relaxed text-slate-700">
                    {activeExplanation.operationalImpact}
                  </p>
                </div>

                {activeExplanation.confirmedFacts.length > 0 && (
                  <div>
                    <p className="font-semibold text-emerald-800">Confirmed Facts</p>
                    <ul className="mt-1 space-y-1 text-slate-700">
                      {activeExplanation.confirmedFacts.map((f, i) => (
                        <li key={i}>• {f}</li>
                      ))}
                    </ul>
                  </div>
                )}

                {activeExplanation.potentialImpacts.length > 0 && (
                  <div>
                    <p className="font-semibold text-amber-800">Potential Impacts</p>
                    <ul className="mt-1 space-y-1 text-slate-700">
                      {activeExplanation.potentialImpacts.map((p, i) => (
                        <li key={i}>• {p}</li>
                      ))}
                    </ul>
                  </div>
                )}

                {activeExplanation.recommendedResolution.length > 0 && (
                  <div>
                    <p className="font-semibold text-blue-800">
                      Recommended Resolution (Advisory)
                    </p>
                    <ol className="mt-1 space-y-1 text-slate-700">
                      {activeExplanation.recommendedResolution.map((r, i) => (
                        <li key={i}>
                          {i + 1}. {r}
                        </li>
                      ))}
                    </ol>
                  </div>
                )}
              </div>
            ) : (
              <p className="mt-2 text-xs text-slate-600">
                Click &ldquo;Explain with AI&rdquo; to generate a grounded root-cause, urgency, and resolution breakdown for {exception.entityDisplayName}.
              </p>
            )}
            </div>
          )}

          <div>
            <h3 className="text-xs font-semibold uppercase tracking-wide text-slate-500">
              Recommended Actions (Advisory)
            </h3>
            {exception.recommendedActions.length === 0 ? (
              <p className="mt-2 text-sm text-slate-600">
                {exception.recommendedAction}
              </p>
            ) : (
              <div className="mt-2 space-y-2.5">
                {exception.recommendedActions.map((action, idx) => (
                  <div
                    key={`${action.route}-${idx}`}
                    className="rounded-lg border border-slate-200 bg-white p-3.5 shadow-xs"
                  >
                    <div className="flex items-start justify-between gap-3">
                      <div>
                        <p className="text-sm font-semibold text-slate-900">
                          {action.title}
                        </p>
                        <p className="mt-1 text-xs leading-relaxed text-slate-600">
                          {action.description}
                        </p>
                      </div>
                      <Link
                        href={action.route}
                        onClick={onClose}
                        className="inline-flex shrink-0 items-center gap-1 rounded-md bg-blue-600 px-2.5 py-1.5 text-xs font-medium text-white hover:bg-blue-700"
                      >
                        Open
                        <ArrowUpRight className="h-3.5 w-3.5" />
                      </Link>
                    </div>
                  </div>
                ))}
              </div>
            )}
          </div>

          <dl className="divide-y divide-slate-100 rounded-lg border border-slate-200 px-4 text-xs">
            <div className="flex items-center justify-between py-2.5">
              <dt className="flex items-center gap-1.5 text-slate-500">
                <Layers className="h-3.5 w-3.5" />
                Related Module
              </dt>
              <dd className="font-medium text-slate-900">
                <Link
                  href={exception.relatedRoute}
                  onClick={onClose}
                  className="text-blue-600 hover:underline"
                >
                  {exception.relatedModule}
                </Link>
              </dd>
            </div>
            <div className="flex items-center justify-between py-2.5">
              <dt className="flex items-center gap-1.5 text-slate-500">
                <Clock className="h-3.5 w-3.5" />
                Detected At
              </dt>
              <dd className="font-medium text-slate-900">
                {formatUtc(exception.detectedAtUtc)}
              </dd>
            </div>
          </dl>
        </div>
      </aside>
    </div>
  );
}

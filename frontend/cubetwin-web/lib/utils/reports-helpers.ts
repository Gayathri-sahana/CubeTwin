import type {
  DateRangePreset,
  FleetUtilizationResponse,
  ReportExportFormat,
  ReportExportType,
  VisionAlertsAnalyticsResponse,
} from "../types/reports";

export function computeDateRangeFromPreset(
  preset: DateRangePreset,
  customFrom = "",
  customTo = "",
  now: Date = new Date(),
): { from?: string; to?: string; error?: string } {
  if (preset === "all") {
    return {};
  }

  if (preset === "custom") {
    const fromIso = customFrom
      ? new Date(`${customFrom}T00:00:00.000Z`).toISOString()
      : undefined;
    const toIso = customTo
      ? new Date(`${customTo}T23:59:59.999Z`).toISOString()
      : undefined;
    if (fromIso && toIso && fromIso > toIso) {
      return {
        error: "Start date must be earlier than or equal to end date.",
      };
    }
    return { from: fromIso, to: toIso };
  }

  const days = preset === "7d" ? 7 : preset === "30d" ? 30 : 90;
  const toIso = now.toISOString();
  const fromDate = new Date(now.getTime() - days * 24 * 60 * 60 * 1000);
  return { from: fromDate.toISOString(), to: toIso };
}

export function buildReportQueryString(from?: string, to?: string): string {
  const params = new URLSearchParams();
  if (from) params.set("from", from);
  if (to) params.set("to", to);
  const qs = params.toString();
  return qs ? `?${qs}` : "";
}

export function buildReportExportPath(
  type: ReportExportType,
  format: ReportExportFormat,
  from?: string,
  to?: string,
): string {
  const params = new URLSearchParams({ type, format });
  if (from) params.set("from", from);
  if (to) params.set("to", to);
  return `/api/reports/export?${params.toString()}`;
}

export function parseContentDispositionFilename(
  headerValue: string | null | undefined,
  fallback: string,
): string {
  if (!headerValue) return fallback;
  const utf8Match = /filename\*=UTF-8''([^;\n]+)/i.exec(headerValue);
  if (utf8Match?.[1]) {
    try {
      return decodeURIComponent(utf8Match[1].trim().replace(/^"|"$/g, ""));
    } catch {
      return utf8Match[1].trim().replace(/^"|"$/g, "");
    }
  }
  const simpleMatch = /filename="?([^";\n]+)"?/i.exec(headerValue);
  return simpleMatch?.[1]?.trim() || fallback;
}

export function formatKpiPct(value: number | null | undefined): string {
  if (value === null || value === undefined || Number.isNaN(value)) {
    return "N/A";
  }
  return `${value.toFixed(1)}%`;
}

export function formatMttrMinutes(minutes: number | null | undefined): string {
  if (minutes === null || minutes === undefined || Number.isNaN(minutes)) {
    return "N/A";
  }
  if (minutes >= 60) {
    const hrs = Math.floor(minutes / 60);
    const rem = Math.round(minutes % 60);
    return `${hrs}h ${rem}m`;
  }
  return `${minutes.toFixed(1)} min`;
}

export function buildStopOutcomeChartData(fleet: FleetUtilizationResponse) {
  const completed = fleet.routes.reduce((sum, r) => sum + r.completedStops, 0);
  const skipped = fleet.routes.reduce((sum, r) => sum + r.skippedStops, 0);
  const pending = fleet.routes.reduce((sum, r) => sum + r.pendingStops, 0);
  const arrived = fleet.routes.reduce((sum, r) => sum + r.arrivedStops, 0);
  return [
    { name: "Completed", count: completed },
    { name: "Skipped", count: skipped },
    { name: "Arrived", count: arrived },
    { name: "Pending", count: pending },
  ];
}

export function buildConfidenceChartData(
  visionAlerts: VisionAlertsAnalyticsResponse,
) {
  const dist = visionAlerts.confidenceDistribution;
  return [
    { bucket: "High (>=80%)", count: dist.highConfidenceCount },
    { bucket: "Medium (50-79%)", count: dist.mediumConfidenceCount },
    { bucket: "Low (<50%)", count: dist.lowConfidenceCount },
    { bucket: "Unscored", count: dist.unscoredImageParcelCount },
  ];
}

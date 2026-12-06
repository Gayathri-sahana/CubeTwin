import { request } from "@/lib/api/parcels";
import type {
  FleetUtilizationResponse,
  ParcelAnalyticsResponse,
  ReportExportFormat,
  ReportExportType,
  ReportSummaryResponse,
  VisionAlertsAnalyticsResponse,
} from "@/lib/types/reports";
import {
  buildReportExportPath,
  buildReportQueryString,
  parseContentDispositionFilename,
} from "@/lib/utils/reports-helpers";

export async function getReportSummary(
  from?: string,
  to?: string,
): Promise<ReportSummaryResponse> {
  const response = await request(
    `/api/reports/summary${buildReportQueryString(from, to)}`,
  );
  return response.json();
}

export async function getParcelAnalytics(
  from?: string,
  to?: string,
): Promise<ParcelAnalyticsResponse> {
  const response = await request(
    `/api/reports/parcels${buildReportQueryString(from, to)}`,
  );
  return response.json();
}

export async function getFleetUtilization(
  from?: string,
  to?: string,
): Promise<FleetUtilizationResponse> {
  const response = await request(
    `/api/reports/fleet-utilization${buildReportQueryString(from, to)}`,
  );
  return response.json();
}

export async function getVisionAlertsAnalytics(
  from?: string,
  to?: string,
): Promise<VisionAlertsAnalyticsResponse> {
  const response = await request(
    `/api/reports/vision-alerts${buildReportQueryString(from, to)}`,
  );
  return response.json();
}

export async function downloadReportExport(
  type: ReportExportType,
  format: ReportExportFormat,
  from?: string,
  to?: string,
): Promise<string> {
  const path = buildReportExportPath(type, format, from, to);
  const response = await request(path);
  const blob = await response.blob();
  const filename = parseContentDispositionFilename(
    response.headers.get("content-disposition"),
    `cubetwin-${type}.${format}`,
  );

  const objectUrl = URL.createObjectURL(blob);
  const anchor = document.createElement("a");
  anchor.href = objectUrl;
  anchor.download = filename;
  document.body.appendChild(anchor);
  anchor.click();
  anchor.remove();
  URL.revokeObjectURL(objectUrl);

  return filename;
}

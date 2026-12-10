import type { AlertSummaryItem } from "@/lib/types/alert";
import type { DailyParcelTrend } from "@/lib/types/reports";

export type DashboardTrendPoint = {
  date: string;
  label: string;
  intakeCount: number;
  deliveredCount: number;
};

export function mapDailyTrendsForChart(
  trends: DailyParcelTrend[],
): DashboardTrendPoint[] {
  return trends.map((item) => ({
    date: item.date,
    label: item.date.length >= 10 ? item.date.slice(5, 10) : item.date,
    intakeCount: item.intakeCount,
    deliveredCount: item.deliveredStatusCount,
  }));
}

export function summarizeTrendCounts(points: DashboardTrendPoint[]): {
  totalIntake: number;
  totalDelivered: number;
} {
  return points.reduce(
    (acc, p) => ({
      totalIntake: acc.totalIntake + p.intakeCount,
      totalDelivered: acc.totalDelivered + p.deliveredCount,
    }),
    { totalIntake: 0, totalDelivered: 0 },
  );
}

export function formatAlertActivitySubtitle(alert: AlertSummaryItem): string {
  const refs = [
    alert.parcelTrackingNumber,
    alert.truckCode,
    alert.routeCode,
  ].filter(Boolean);
  if (refs.length > 0) {
    return `${alert.alertCode} · ${refs.join(" · ")} — ${alert.message}`;
  }
  return `${alert.alertCode} — ${alert.message}`;
}

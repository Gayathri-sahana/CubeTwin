import test from "node:test";
import assert from "node:assert/strict";
import {
  buildConfidenceChartData,
  buildReportExportPath,
  buildReportQueryString,
  buildStopOutcomeChartData,
  computeDateRangeFromPreset,
  formatKpiPct,
  formatMttrMinutes,
  parseContentDispositionFilename,
} from "./reports-helpers.ts";

test("computeDateRangeFromPreset builds UTC ranges and validates custom bounds", () => {
  const now = new Date("2026-12-06T12:00:00.000Z");
  const r7 = computeDateRangeFromPreset("7d", "", "", now);
  assert.equal(r7.from, "2026-11-29T12:00:00.000Z");
  assert.equal(r7.to, "2026-12-06T12:00:00.000Z");

  const rAll = computeDateRangeFromPreset("all", "", "", now);
  assert.equal(rAll.from, undefined);
  assert.equal(rAll.to, undefined);

  const rBad = computeDateRangeFromPreset("custom", "2026-12-10", "2026-12-01");
  assert.ok(rBad.error);
});

test("buildReportQueryString and buildReportExportPath construct expected URLs", () => {
  assert.equal(buildReportQueryString(undefined, undefined), "");
  assert.equal(
    buildReportQueryString("2026-12-01T00:00:00.000Z", "2026-12-06T23:59:59.999Z"),
    "?from=2026-12-01T00%3A00%3A00.000Z&to=2026-12-06T23%3A59%3A59.999Z",
  );
  assert.equal(
    buildReportExportPath("loading-plans", "csv", "2026-12-01T00:00:00.000Z"),
    "/api/reports/export?type=loading-plans&format=csv&from=2026-12-01T00%3A00%3A00.000Z",
  );
});

test("parseContentDispositionFilename preserves server filename and falls back cleanly", () => {
  assert.equal(
    parseContentDispositionFilename(
      'attachment; filename="cubetwin-parcels-20261206T120000Z.csv"',
      "fallback.csv",
    ),
    "cubetwin-parcels-20261206T120000Z.csv",
  );
  assert.equal(
    parseContentDispositionFilename(null, "fallback.json"),
    "fallback.json",
  );
});

test("formatKpiPct and formatMttrMinutes render N/A for unavailable metrics", () => {
  assert.equal(formatKpiPct(null), "N/A");
  assert.equal(formatKpiPct(undefined), "N/A");
  assert.equal(formatKpiPct(0), "0.0%");
  assert.equal(formatKpiPct(87.345), "87.3%");

  assert.equal(formatMttrMinutes(null), "N/A");
  assert.equal(formatMttrMinutes(45.5), "45.5 min");
  assert.equal(formatMttrMinutes(135), "2h 15m");
});

test("chart data mappers aggregate stop outcomes and confidence buckets", () => {
  const stopData = buildStopOutcomeChartData({
    fromUtc: null,
    toUtc: null,
    fleetWeightUtilizationPct: 0,
    avgLoadPlanVolumeUtilizationPct: null,
    loadPlanPlacementSuccessRatePct: null,
    nonCancelledRouteCount: 1,
    completedRouteCount: 0,
    cancelledRouteCount: 0,
    routeCompletionRatePct: 0,
    stopCompletionRatePct: 50,
    stopsWithTimingDataCount: 0,
    onTimeStopArrivalRatePct: null,
    trucks: [],
    routes: [
      {
        routeId: "r1",
        routeCode: "RT-1",
        routeName: "R1",
        truckCode: "TRK-1",
        status: "InProgress",
        totalStops: 4,
        completedStops: 1,
        skippedStops: 1,
        pendingStops: 1,
        arrivedStops: 1,
        assignedParcelCount: 2,
      },
    ],
  });
  assert.deepEqual(stopData, [
    { name: "Completed", count: 1 },
    { name: "Skipped", count: 1 },
    { name: "Arrived", count: 1 },
    { name: "Pending", count: 1 },
  ]);

  const confData = buildConfidenceChartData({
    fromUtc: null,
    toUtc: null,
    registrationMethodBreakdown: [],
    verificationFunnel: {
      totalImageParcels: 4,
      pendingCount: 1,
      estimatedCount: 1,
      verifiedCount: 2,
      verificationRatePct: 50,
    },
    confidenceDistribution: {
      scoredParcelCount: 3,
      unscoredImageParcelCount: 1,
      averageConfidencePct: 75,
      highConfidenceCount: 1,
      mediumConfidenceCount: 1,
      lowConfidenceCount: 1,
    },
    totalAlerts: 0,
    activeAlerts: 0,
    resolvedAlerts: 0,
    dismissedAlerts: 0,
    meanTimeToResolveMinutes: null,
    alertSeverityBreakdown: [],
    alertCategoryBreakdown: [],
    alertStatusBreakdown: [],
  });
  assert.deepEqual(confData, [
    { bucket: "High (>=80%)", count: 1 },
    { bucket: "Medium (50-79%)", count: 1 },
    { bucket: "Low (<50%)", count: 1 },
    { bucket: "Unscored", count: 1 },
  ]);
});

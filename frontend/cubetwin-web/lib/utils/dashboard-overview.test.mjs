import test from "node:test";
import assert from "node:assert/strict";
import { register } from "node:module";
import path from "node:path";
import { pathToFileURL } from "node:url";

const rootUrl = pathToFileURL(path.resolve(import.meta.dirname, "../..") + "/").href;
register(
  `data:text/javascript,export function resolve(specifier, context, next) {
    if (specifier.startsWith("@/")) {
      const target = new URL(specifier.slice(2), ${JSON.stringify(rootUrl)}).href;
      return next(target.endsWith(".ts") ? target : target + ".ts", context);
    }
    return next(specifier, context);
  }`,
);

const {
  formatAlertActivitySubtitle,
  mapDailyTrendsForChart,
  summarizeTrendCounts,
} = await import("./dashboard-overview.ts");
const { ApiError, request } = await import("../api/parcels.ts");

test("mapDailyTrendsForChart maps dailyIntakeTrends and summarizes totals", () => {
  const points = mapDailyTrendsForChart([
    {
      date: "2026-12-05",
      intakeCount: 4,
      deliveredStatusCount: 2,
      exceptionStatusCount: 0,
      totalWeightKg: 40,
      totalVolumeM3: 0.4,
    },
    {
      date: "2026-12-06",
      intakeCount: 8,
      deliveredStatusCount: 3,
      exceptionStatusCount: 1,
      totalWeightKg: 90,
      totalVolumeM3: 0.9,
    },
  ]);

  assert.equal(points.length, 2);
  assert.equal(points[0].label, "12-05");
  assert.equal(points[1].intakeCount, 8);
  assert.deepEqual(summarizeTrendCounts(points), {
    totalIntake: 12,
    totalDelivered: 5,
  });
  assert.deepEqual(summarizeTrendCounts([]), {
    totalIntake: 0,
    totalDelivered: 0,
  });
});

test("formatAlertActivitySubtitle includes parcel, truck, and route snapshots when present", () => {
  const withRefs = formatAlertActivitySubtitle({
    id: "a1",
    alertCode: "ALT-0001",
    category: "Operations",
    alertType: "TruckWeightExceeded",
    severity: "High",
    status: "New",
    title: "Overweight truck",
    message: "Weight limit exceeded",
    parcelTrackingNumber: "CV-100",
    truckCode: "TRK-104",
    routeCode: "MDU-CHN",
    assignedToRole: null,
    assignedToUserId: null,
    assignedToDisplayName: null,
    dedupeKey: null,
    parcelId: null,
    truckId: null,
    routeId: null,
    routeStopId: null,
    routeStopName: null,
    recipientRoles: [],
    escalationLevel: 0,
    lastEscalatedAt: null,
    createdAt: "2026-12-06T12:00:00Z",
    updatedAt: "2026-12-06T12:00:00Z",
  });
  assert.equal(
    withRefs,
    "ALT-0001 · CV-100 · TRK-104 · MDU-CHN — Weight limit exceeded",
  );
});

test("request() aborts with 408 ApiError on timeout and preserves caller cancellation", async () => {
  const originalFetch = globalThis.fetch;
  globalThis.fetch = (_url, init) =>
    new Promise((_resolve, reject) => {
      init?.signal?.addEventListener("abort", () => {
        const err = new Error("Aborted");
        err.name = "AbortError";
        reject(err);
      });
    });

  try {
    await assert.rejects(
      () => request("/api/control-tower/overview", { timeoutMs: 25 }),
      (err) => err instanceof ApiError && err.status === 408,
    );

    const callerController = new AbortController();
    setTimeout(() => callerController.abort("user-navigated"), 15);

    await assert.rejects(
      () =>
        request("/api/parcels", {
          timeoutMs: 5000,
          signal: callerController.signal,
        }),
      (err) => !(err instanceof ApiError && err.status === 408),
    );
  } finally {
    globalThis.fetch = originalFetch;
  }
});

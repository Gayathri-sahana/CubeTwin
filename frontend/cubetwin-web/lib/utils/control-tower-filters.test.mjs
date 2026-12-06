import test from "node:test";
import assert from "node:assert/strict";
import {
  CONTROL_TOWER_DEFAULT_CATEGORIES,
  CONTROL_TOWER_ENTITY_TYPES,
  filterControlTowerExceptions,
  formatEntityTypeLabel,
  getAvailableControlTowerCategories,
  parseCorrelatedAlertTags,
} from "./control-tower-filters.ts";

const sampleExceptions = [
  {
    id: "ACTIVE_ROUTE_WITH_UNPLACED_PARCELS:Route:r1",
    ruleCode: "ACTIVE_ROUTE_WITH_UNPLACED_PARCELS",
    severity: "High",
    category: "Route Operations",
    entityType: "Route",
    entityId: "r1",
    entityDisplayName: "RT-101",
    summary: "Active InProgress route RT-101 (TRK-104) has 2 parcel(s) not placed.",
    rootCause:
      "Open stops on route RT-101 contain unplaced parcels. Correlated [Active Alert ALT-2026-01 | High | Acknowledged | Route/RouteStopSkipped]: Stop skipped.",
    impactAssessment: "Dispatch incomplete.",
    recommendedAction: "Confirm loading plan.",
    recommendedActions: [],
    detectedAtUtc: "2026-12-06T00:00:00Z",
    relatedModule: "Fleet & Routes",
    relatedRoute: "/routes",
  },
  {
    id: "ACTIVE_OPERATIONAL_ALERT:Alert:a1",
    ruleCode: "ACTIVE_OPERATIONAL_ALERT",
    severity: "Critical",
    category: "Route",
    entityType: "Alert",
    entityId: "a1",
    entityDisplayName: "ALT-2026-99",
    summary: "Route cancelled after dispatch (Route RT-999) [New]",
    rootCause: "[Active Alert ALT-2026-99 | Critical | New | Route/RouteCancelledAfterDispatch] Cancelled.",
    impactAssessment: "Active alert.",
    recommendedAction: "Inspect alert.",
    recommendedActions: [],
    detectedAtUtc: "2026-12-06T00:00:00Z",
    relatedModule: "Operational Alerts",
    relatedRoute: "/alerts/a1",
  },
];

test("default categories and entity types include Route Operations, Route, and Alert", () => {
  assert.ok(CONTROL_TOWER_DEFAULT_CATEGORIES.includes("Route Operations"));
  assert.ok(CONTROL_TOWER_ENTITY_TYPES.includes("Route"));
  assert.ok(CONTROL_TOWER_ENTITY_TYPES.includes("Alert"));
  assert.equal(formatEntityTypeLabel("LoadingPlan"), "Loading Plan");
});

test("filterControlTowerExceptions filters by Route Operations, Route, Alert, and correlated alert code", () => {
  const byCat = filterControlTowerExceptions(sampleExceptions, {
    category: "Route Operations",
  });
  assert.deepEqual(
    byCat.map((e) => e.entityDisplayName),
    ["RT-101"],
  );

  const byRouteEntity = filterControlTowerExceptions(sampleExceptions, {
    entityType: "Route",
  });
  assert.deepEqual(
    byRouteEntity.map((e) => e.entityDisplayName),
    ["RT-101"],
  );

  const byAlertEntity = filterControlTowerExceptions(sampleExceptions, {
    entityType: "Alert",
  });
  assert.deepEqual(
    byAlertEntity.map((e) => e.entityDisplayName),
    ["ALT-2026-99"],
  );

  // Preserves filters across refreshes when searching correlated alert code
  const byCorrelatedSearch = filterControlTowerExceptions(sampleExceptions, {
    category: "Route Operations",
    entityType: "Route",
    searchQuery: "ALT-2026-01",
  });
  assert.deepEqual(
    byCorrelatedSearch.map((e) => e.entityDisplayName),
    ["RT-101"],
  );

  const mergedCategories = getAvailableControlTowerCategories(sampleExceptions);
  assert.ok(mergedCategories.includes("Route Operations"));
  assert.ok(mergedCategories.includes("Route"));
});

test("parseCorrelatedAlertTags extracts alert metadata from correlated and standalone exceptions", () => {
  const correlated = parseCorrelatedAlertTags(sampleExceptions[0].rootCause);
  assert.equal(correlated.length, 1);
  assert.equal(correlated[0].alertCode, "ALT-2026-01");
  assert.equal(correlated[0].severity, "High");
  assert.equal(correlated[0].status, "Acknowledged");
  assert.equal(correlated[0].categoryAndType, "Route/RouteStopSkipped");

  const standalone = parseCorrelatedAlertTags(sampleExceptions[1].rootCause);
  assert.equal(standalone.length, 1);
  assert.equal(standalone[0].alertCode, "ALT-2026-99");
  assert.equal(standalone[0].categoryAndType, "Route/RouteCancelledAfterDispatch");
});

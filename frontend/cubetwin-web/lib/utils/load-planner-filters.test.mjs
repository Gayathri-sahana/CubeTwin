import test from "node:test";
import assert from "node:assert/strict";
import {
  filterEligibleParcelsForSession,
  isParcelEligibleForTruck,
} from "./load-planner-filters.ts";

function makeParcel(id, truckId = null) {
  return {
    id,
    trackingNumber: `PKG-${id}`,
    destination: "Hub",
    lengthM: 0.4,
    widthM: 0.3,
    heightM: 0.2,
    weightKg: 10,
    volumeCm3: 24000,
    volumeM3: 0.024,
    deliverySequence: 1,
    fragile: false,
    status: "Received",
    truckId,
    routeId: null,
    routeCode: null,
    routeName: null,
    routeStopId: null,
    routeStopSequence: null,
    routeStopName: null,
    createdAtUtc: "2026-12-06T00:00:00Z",
    updatedAtUtc: "2026-12-06T00:00:00Z",
  };
}

test("filterEligibleParcelsForSession excludes parcels assigned to other trucks", () => {
  const parcels = [
    makeParcel("p1", "TRK-104"),
    makeParcel("p2", "IT1-8123"),
    makeParcel("p3", null),
  ];

  const forIt1 = filterEligibleParcelsForSession(parcels, "IT1-8123", null);
  assert.deepEqual(
    forIt1.map((p) => p.id),
    ["p2", "p3"],
  );
  assert.equal(isParcelEligibleForTruck(parcels[0], "IT1-8123"), false);
});

test("filterEligibleParcelsForSession restricts to open stops when a route is selected", () => {
  const parcels = [
    makeParcel("p1", "IT1-8123"),
    makeParcel("p2", "IT1-8123"),
    makeParcel("p3", null),
  ];

  const routeDetail = {
    id: "rt-1",
    routeCode: "RT-1",
    routeName: "Route 1",
    truckId: "trk-it1",
    truckCode: "IT1-8123",
    status: "Planned",
    stops: [
      {
        id: "s1",
        sequenceNumber: 1,
        stopName: "Stop 1",
        destination: "City A",
        status: "Pending",
        parcelCount: 1,
        parcels: [{ parcelId: "p1" }],
      },
      {
        id: "s2",
        sequenceNumber: 2,
        stopName: "Stop 2",
        destination: "City B",
        status: "Completed",
        parcelCount: 1,
        parcels: [{ parcelId: "p2" }],
      },
    ],
  };

  const filtered = filterEligibleParcelsForSession(parcels, "IT1-8123", routeDetail);
  assert.deepEqual(
    filtered.map((p) => p.id),
    ["p1"],
  );
});

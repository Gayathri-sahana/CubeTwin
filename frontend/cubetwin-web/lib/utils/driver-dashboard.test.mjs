import test from "node:test";
import assert from "node:assert/strict";
import {
  buildParcelLookupMap,
  calculateTruckVolumeM3,
  computeDriverRouteProgress,
  sortStopsBySequence,
} from "./driver-dashboard.ts";

test("calculateTruckVolumeM3 computes volume from dimensions and returns null if invalid", () => {
  assert.equal(
    calculateTruckVolumeM3({ lengthM: 5, widthM: 2, heightM: 2 }),
    20,
  );
  assert.equal(
    calculateTruckVolumeM3({ lengthM: 0, widthM: 2, heightM: 2 }),
    null,
  );
  assert.equal(calculateTruckVolumeM3(null), null);
});

test("sortStopsBySequence orders stops ascending without mutating input", () => {
  const input = [
    { sequenceNumber: 3, stopName: "C" },
    { sequenceNumber: 1, stopName: "A" },
    { sequenceNumber: 2, stopName: "B" },
  ];
  const sorted = sortStopsBySequence(input);
  assert.deepEqual(
    sorted.map((s) => s.sequenceNumber),
    [1, 2, 3],
  );
  assert.equal(input[0].sequenceNumber, 3);
});

test("computeDriverRouteProgress calculates stop progress, remaining workload, and final destination", () => {
  const detail = {
    id: "rt-1",
    routeCode: "RT-101",
    routeName: "North Loop",
    truckId: "trk-1",
    truck: {
      id: "trk-1",
      truckCode: "TRK-101",
      registrationNumber: "REG-101",
      truckType: "Box Truck",
      maxWeightCapacity: 500,
      status: "InUse",
    },
    status: "InProgress",
    createdAt: "2026-12-06T08:00:00Z",
    updatedAt: "2026-12-06T09:00:00Z",
    stopCount: 3,
    parcelCount: 3,
    assignedWeight: 45,
    remainingWeight: 455,
    stops: [
      {
        id: "s2",
        routeId: "rt-1",
        stopName: "Midtown",
        destination: "Midtown Hub",
        address: "45 Main St",
        sequenceNumber: 2,
        status: "Pending",
        estimatedArrival: "2026-12-06T12:00:00Z",
        actualArrival: null,
        parcelCount: 1,
        assignedWeight: 15,
        parcels: [],
      },
      {
        id: "s1",
        routeId: "rt-1",
        stopName: "Dock 1",
        destination: "Port",
        address: null,
        sequenceNumber: 1,
        status: "Completed",
        estimatedArrival: "2026-12-06T10:00:00Z",
        actualArrival: "2026-12-06T09:50:00Z",
        parcelCount: 1,
        assignedWeight: 10,
        parcels: [],
      },
      {
        id: "s3",
        routeId: "rt-1",
        stopName: "Terminal",
        destination: "South Terminal",
        address: null,
        sequenceNumber: 3,
        status: "Pending",
        estimatedArrival: "2026-12-06T14:00:00Z",
        actualArrival: null,
        parcelCount: 1,
        assignedWeight: 20,
        parcels: [],
      },
    ],
  };

  const progress = computeDriverRouteProgress(detail);
  assert.equal(progress.totalStops, 3);
  assert.equal(progress.completedStops, 1);
  assert.equal(progress.remainingStops, 2);
  assert.equal(progress.completionPct, 33);
  assert.equal(progress.totalLoadWeightKg, 45);
  assert.equal(progress.remainingWorkloadKg, 35);
  assert.equal(progress.remainingParcelCount, 2);
  assert.equal(progress.finalDestination, "South Terminal");
  assert.equal(progress.nextEta, "2026-12-06T12:00:00Z");
  assert.equal(progress.finalEta, "2026-12-06T14:00:00Z");
});

test("buildParcelLookupMap indexes parcel dimensions and volume by id", () => {
  const map = buildParcelLookupMap([
    {
      id: "p1",
      trackingNumber: "PKG-1",
      destination: "City",
      lengthM: 0.5,
      widthM: 0.4,
      heightM: 0.3,
      weightKg: 10,
      volumeCm3: 60000,
      volumeM3: 0.06,
      deliverySequence: 1,
      fragile: false,
      status: "Loading",
      truckId: "TRK-1",
      routeId: null,
      routeCode: null,
      routeName: null,
      routeStopId: null,
      routeStopSequence: null,
      routeStopName: null,
      createdAtUtc: "2026-12-06T00:00:00Z",
      updatedAtUtc: "2026-12-06T00:00:00Z",
    },
  ]);

  assert.deepEqual(map.get("p1"), {
    lengthM: 0.5,
    widthM: 0.4,
    heightM: 0.3,
    volumeM3: 0.06,
  });
  assert.equal(map.get("missing"), undefined);
});

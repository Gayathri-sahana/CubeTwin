import test from "node:test";
import assert from "node:assert/strict";
import {
  filterPendingProcessingParcels,
  filterPendingVerificationParcels,
  selectNextPendingParcelId,
} from "./verification-queue.ts";

function makeParcel(id, measurementStatus, extras = {}) {
  return {
    id,
    trackingNumber: `TRK-${id}`,
    name: `Parcel ${id}`,
    category: "Standard Box",
    description: null,
    destination: "Hub",
    lengthM: 0.4,
    widthM: 0.3,
    heightM: 0.2,
    weightKg: 5,
    volumeCm3: 24000,
    volumeM3: 0.024,
    fragile: false,
    truckId: null,
    deliverySequence: 1,
    routeId: null,
    routeCode: null,
    routeName: null,
    routeStopId: null,
    routeStopSequence: null,
    routeStopName: null,
    status: "Received",
    registrationMethod: "IMAGE",
    measurementStatus,
    aiDetected: true,
    imageReference: `${id}.jpg`,
    secondaryImageReference: null,
    confidenceScore: 0.9,
    detectionResult: null,
    readyForLoadPlanner: measurementStatus === "VERIFIED",
    createdAtUtc: "2026-12-06T00:00:00Z",
    updatedAtUtc: "2026-12-06T00:00:00Z",
    ...extras,
  };
}

test("filterPendingProcessingParcels keeps only PENDING parcels and excludes ESTIMATED/VERIFIED", () => {
  const parcels = [
    makeParcel("p1", "VERIFIED"),
    makeParcel("p2", "ESTIMATED"),
    makeParcel("p3", "PENDING"),
  ];

  const pendingProcessing = filterPendingProcessingParcels(parcels);
  assert.deepEqual(
    pendingProcessing.map((p) => p.id),
    ["p3"],
  );
});

test("filterPendingVerificationParcels removes VERIFIED parcels and keeps PENDING/ESTIMATED", () => {
  const parcels = [
    makeParcel("p1", "VERIFIED"),
    makeParcel("p2", "ESTIMATED"),
    makeParcel("p3", "PENDING"),
  ];

  const pending = filterPendingVerificationParcels(parcels);
  assert.deepEqual(
    pending.map((p) => p.id),
    ["p2", "p3"],
  );
});

test("selectNextPendingParcelId auto-advances when just-verified preferredId is no longer pending", () => {
  const afterVerifyList = [
    makeParcel("p1", "VERIFIED"),
    makeParcel("p2", "ESTIMATED"),
    makeParcel("p3", "PENDING"),
  ];

  const pending = filterPendingVerificationParcels(afterVerifyList);
  const nextId = selectNextPendingParcelId(pending, { preferredId: "p1" });
  assert.equal(nextId, "p2");
});

test("selectNextPendingParcelId returns empty string when all parcels are verified", () => {
  const afterVerifyList = [
    makeParcel("p1", "VERIFIED"),
    makeParcel("p2", "VERIFIED"),
  ];

  const pending = filterPendingVerificationParcels(afterVerifyList);
  assert.equal(pending.length, 0);
  assert.equal(selectNextPendingParcelId(pending, { preferredId: "p1" }), "");
});

test("selectNextPendingParcelId preserves failed parcel selection when still pending", () => {
  const stillPendingList = [
    makeParcel("p1", "ESTIMATED", { truckId: "trk-1", routeId: "rt-1", routeStopId: "st-1" }),
    makeParcel("p2", "PENDING"),
  ];

  const pending = filterPendingVerificationParcels(stillPendingList);
  const nextId = selectNextPendingParcelId(pending, { preferredId: "p1" });
  assert.equal(nextId, "p1");
});

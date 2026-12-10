import test from "node:test";
import assert from "node:assert/strict";
import {
  getActiveTruckParcels,
  getAssignableParcelsForRoute,
} from "./route-parcels.ts";

const sampleParcels = [
  {
    id: "p-delivered",
    trackingNumber: "ITP1-8123",
    destination: "Mumbai",
    lengthM: 0.5,
    widthM: 0.4,
    heightM: 0.3,
    weightKg: 10,
    deliverySequence: 1,
    fragile: false,
    status: "Delivered",
    truckId: "IT1-8123",
  },
  {
    id: "p-loading",
    trackingNumber: "CV-20261204-1427",
    destination: "Mumbai",
    lengthM: 0.4401,
    widthM: 0.3616,
    heightM: 0.4086,
    weightKg: 34,
    deliverySequence: 2,
    fragile: false,
    status: "Loading",
    truckId: "it1-8123",
  },
  {
    id: "p-loaded-assigned",
    trackingNumber: "CT-2001",
    destination: "Pune",
    lengthM: 0.3,
    widthM: 0.2,
    heightM: 0.2,
    weightKg: 12,
    deliverySequence: 3,
    fragile: false,
    status: "Loaded",
    truckId: "IT1-8123",
  },
  {
    id: "p-other-truck",
    trackingNumber: "CT-3001",
    destination: "Delhi",
    lengthM: 0.3,
    widthM: 0.2,
    heightM: 0.2,
    weightKg: 15,
    deliverySequence: 4,
    fragile: false,
    status: "Received",
    truckId: "TRK-104",
  },
];

test("getActiveTruckParcels excludes Delivered parcels and keeps Loading parcels", () => {
  const active = getActiveTruckParcels(sampleParcels, "IT1-8123");
  assert.deepEqual(
    active.map((p) => p.id),
    ["p-loading", "p-loaded-assigned"],
  );
});

test("getAssignableParcelsForRoute excludes Delivered and already-assigned route parcels while keeping Loading selectable", () => {
  const assignable = getAssignableParcelsForRoute(
    sampleParcels,
    "IT1-8123",
    new Set(["p-loaded-assigned"]),
  );
  assert.deepEqual(
    assignable.map((p) => p.id),
    ["p-loading"],
  );
});

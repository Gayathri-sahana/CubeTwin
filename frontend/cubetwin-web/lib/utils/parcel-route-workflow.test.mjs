import test from "node:test";
import assert from "node:assert/strict";
import {
  createParcelWithOptionalRoute,
  deriveParcelDestinationAndSequence,
  findConfirmedLoadPlanForParcel,
  getAssignableStopsForParcelIntake,
  getPlannedRoutesForTruck,
  getRoutesForTruck,
  updateParcelWithRouteReassignment,
} from "./parcel-route-workflow.ts";

const sampleInput = {
  trackingNumber: "CT-9001",
  destination: "Hub West",
  lengthM: 0.5,
  widthM: 0.4,
  heightM: 0.3,
  weightKg: 12,
  deliverySequence: 2,
  fragile: false,
  status: "Received",
  truckId: "TRK-104",
};

test("truck selection filters Planned routes for Add and active routes for Edit", () => {
  const routes = [
    { id: "r1", truckId: "t1", status: "Planned", routeCode: "RT-1" },
    { id: "r2", truckId: "t1", status: "InProgress", routeCode: "RT-2" },
    { id: "r3", truckId: "t2", status: "Planned", routeCode: "RT-3" },
    { id: "r4", truckId: "t1", status: "Completed", routeCode: "RT-4" },
  ];
  assert.deepEqual(
    getPlannedRoutesForTruck(routes, "t1").map((r) => r.id),
    ["r1"],
  );
  assert.deepEqual(
    getRoutesForTruck(routes, "t1", true).map((r) => r.id),
    ["r1", "r2"],
  );
  assert.deepEqual(getPlannedRoutesForTruck(routes, ""), []);
});

test("stops are sorted ascending by sequenceNumber and derive destination/sequence", () => {
  const stops = [
    { id: "s3", sequenceNumber: 3, status: "Pending", destination: "Zone C" },
    { id: "s1", sequenceNumber: 1, status: "Completed", destination: "Zone A" },
    { id: "s2", sequenceNumber: 2, status: "Arrived", destination: "Zone B" },
  ];
  const assignable = getAssignableStopsForParcelIntake(stops);
  assert.deepEqual(
    assignable.map((s) => s.id),
    ["s2", "s3"],
  );

  assert.deepEqual(deriveParcelDestinationAndSequence(assignable[0]), {
    destination: "Zone B",
    deliverySequence: 2,
  });
  assert.deepEqual(
    deriveParcelDestinationAndSequence(null, { destination: "Existing", deliverySequence: 4 }),
    { destination: "Existing", deliverySequence: 4 },
  );
});

test("findConfirmedLoadPlanForParcel detects Confirmed/Dispatched locking plans only", () => {
  const plans = [
    { id: "lp-draft", planCode: "LP-1", status: "Draft", placedParcels: [{ parcelId: "p-1" }] },
    { id: "lp-conf", planCode: "LP-2", status: "Confirmed", placedParcels: [{ parcelId: "p-2" }] },
  ];
  assert.equal(findConfirmedLoadPlanForParcel(plans, "p-1"), null);
  assert.equal(findConfirmedLoadPlanForParcel(plans, "p-2")?.id, "lp-conf");
});

test("createParcelWithOptionalRoute handles manual creation, stop assignment, and partial-failure recovery", async () => {
  let assignCalled = false;
  const manual = await createParcelWithOptionalRoute(
    { ...sampleInput, truckId: null },
    null,
    async (payload) => ({ id: "p-1", ...payload }),
    async () => {
      assignCalled = true;
    },
  );
  assert.equal(manual.status, "completed");
  assert.equal(manual.routeAssigned, false);
  assert.equal(assignCalled, false);

  const calls = [];
  const ok = await createParcelWithOptionalRoute(
    sampleInput,
    { routeId: "r-1", stopId: "s-2" },
    async (payload) => ({ id: "p-2", ...payload }),
    async (routeId, stopId, parcelId) => {
      calls.push({ routeId, stopId, parcelId });
    },
  );
  assert.equal(ok.status, "completed");
  assert.equal(ok.routeAssigned, true);
  assert.deepEqual(calls, [{ routeId: "r-1", stopId: "s-2", parcelId: "p-2" }]);

  const failed = await createParcelWithOptionalRoute(
    sampleInput,
    { routeId: "r-1", stopId: "s-2" },
    async (payload) => ({ id: "p-3", ...payload }),
    async () => {
      throw new Error("Truck capacity exceeded.");
    },
  );
  assert.equal(failed.status, "partial_failure");
  assert.equal(failed.parcel.id, "p-3");
  assert.match(failed.errorMessage, /Truck capacity exceeded/);
});

test("updateParcelWithRouteReassignment unassigns old stop, updates parcel, and assigns new stop safely", async () => {
  const ops = [];
  const ok = await updateParcelWithRouteReassignment(
    "p-10",
    sampleInput,
    { routeId: "r-old", stopId: "s-old" },
    { routeId: "r-new", stopId: "s-new" },
    async (id, payload) => {
      ops.push(["update", id]);
      return { id, ...payload };
    },
    async (rId, sId, pId) => {
      ops.push(["unassign", rId, sId, pId]);
    },
    async (rId, sId, pId) => {
      ops.push(["assign", rId, sId, pId]);
    },
  );
  assert.equal(ok.status, "completed");
  assert.deepEqual(ops, [
    ["unassign", "r-old", "s-old", "p-10"],
    ["update", "p-10"],
    ["assign", "r-new", "s-new", "p-10"],
  ]);

  // Partial failure when new stop assignment fails after update
  const partial = await updateParcelWithRouteReassignment(
    "p-11",
    sampleInput,
    null,
    { routeId: "r-new", stopId: "s-new" },
    async (id, payload) => ({ id, ...payload }),
    async () => {},
    async () => {
      throw new Error("Route capacity full");
    },
  );
  assert.equal(partial.status, "partial_failure");
  assert.equal(partial.parcel.id, "p-11");
});

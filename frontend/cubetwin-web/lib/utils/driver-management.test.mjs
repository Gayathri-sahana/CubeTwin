import test from "node:test";
import assert from "node:assert/strict";
import {
  filterDrivers,
  getDriverAvailabilityBadge,
  getLicenceStatusBadge,
  getSelectableDriversForTruck,
} from "./driver-management.ts";

const sampleDrivers = [
  {
    id: "d1",
    driverCode: "DRV-0001",
    fullName: "Aarav Sharma",
    phoneNumber: "+91-9800000001",
    hasDrivingLicence: true,
    licenceExpiryDate: "2027-06-01",
    licenceStatus: "Valid",
    isActive: true,
    availabilityStatus: "Available",
    currentAssignment: null,
    createdAtUtc: "2026-12-01T00:00:00Z",
    updatedAtUtc: "2026-12-01T00:00:00Z",
  },
  {
    id: "d2",
    driverCode: "DRV-0002",
    fullName: "Priya Nair",
    phoneNumber: "+91-9800000002",
    hasDrivingLicence: true,
    licenceExpiryDate: "2027-08-15",
    licenceStatus: "Valid",
    isActive: true,
    availabilityStatus: "Assigned",
    currentAssignment: {
      assignmentId: "a2",
      truckId: "t1",
      truckCode: "TRK-101",
      registrationNumber: "KA01AB1001",
      truckType: "Box",
      assignedAtUtc: "2026-12-02T00:00:00Z",
    },
    createdAtUtc: "2026-12-01T00:00:00Z",
    updatedAtUtc: "2026-12-02T00:00:00Z",
  },
  {
    id: "d3",
    driverCode: "DRV-0003",
    fullName: "Vikram Patel",
    phoneNumber: null,
    hasDrivingLicence: false,
    licenceExpiryDate: null,
    licenceStatus: "NotProvided",
    isActive: false,
    availabilityStatus: "Inactive",
    currentAssignment: null,
    createdAtUtc: "2026-12-01T00:00:00Z",
    updatedAtUtc: "2026-12-01T00:00:00Z",
  },
  {
    id: "d4",
    driverCode: "DRV-0004",
    fullName: "Meera Iyer",
    phoneNumber: null,
    hasDrivingLicence: true,
    licenceExpiryDate: "2025-01-01",
    licenceStatus: "Expired",
    isActive: true,
    availabilityStatus: "Available",
    currentAssignment: null,
    createdAtUtc: "2026-12-01T00:00:00Z",
    updatedAtUtc: "2026-12-01T00:00:00Z",
  },
];

test("getSelectableDriversForTruck excludes inactive, expired, and drivers on other trucks", () => {
  const forNewTruck = getSelectableDriversForTruck(sampleDrivers, null);
  assert.deepEqual(
    forNewTruck.map((d) => d.id),
    ["d1"]
  );

  const forTruckT1 = getSelectableDriversForTruck(sampleDrivers, "t1");
  assert.deepEqual(
    forTruckT1.map((d) => d.id),
    ["d1", "d2"]
  );
});

test("filterDrivers filters by availability and search term", () => {
  assert.equal(filterDrivers(sampleDrivers, "Assigned", "").length, 1);
  assert.equal(filterDrivers(sampleDrivers, "All", "TRK-101")[0]?.id, "d2");
  assert.equal(filterDrivers(sampleDrivers, "All", "DRV-0001")[0]?.id, "d1");
});

test("badge helpers return readable labels", () => {
  assert.equal(getDriverAvailabilityBadge("Available").label, "Available");
  assert.equal(getDriverAvailabilityBadge("Assigned").label, "Assigned");
  assert.equal(getLicenceStatusBadge("Expired").label, "Expired");
  assert.equal(getLicenceStatusBadge("ExpiringSoon").label, "Expiring Soon");
});

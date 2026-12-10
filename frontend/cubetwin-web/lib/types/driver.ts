export type DriverLicenceStatus = "NotProvided" | "Valid" | "ExpiringSoon" | "Expired";

export type DriverAvailabilityStatus = "Available" | "Assigned" | "Inactive";

export interface DriverAssignedTruckInfo {
  assignmentId: string;
  truckId: string;
  truckCode: string;
  registrationNumber: string;
  truckType: string;
  assignedAtUtc: string;
}

export interface DriverSummary {
  id: string;
  driverCode: string;
  fullName: string;
  phoneNumber: string | null;
  hasDrivingLicence: boolean;
  licenceExpiryDate: string | null;
  licenceStatus: DriverLicenceStatus;
  isActive: boolean;
  availabilityStatus: DriverAvailabilityStatus;
  currentAssignment: DriverAssignedTruckInfo | null;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface DriverAssignmentHistoryItem {
  id: string;
  driverId: string;
  driverCode: string;
  driverName: string;
  truckId: string;
  truckCode: string;
  registrationNumber: string;
  assignedAtUtc: string;
  releasedAtUtc: string | null;
  isActive: boolean;
}

export interface DriverDetail extends DriverSummary {
  maskedDrivingLicenceNumber: string | null;
  assignmentHistory: DriverAssignmentHistoryItem[];
}

export interface CreateDriverInput {
  fullName: string;
  phoneNumber: string | null;
  drivingLicenceNumber: string | null;
  licenceExpiryDate: string | null;
  isActive: boolean;
}

export interface UpdateDriverInput {
  fullName: string;
  phoneNumber: string | null;
  drivingLicenceNumber: string | null;
  licenceExpiryDate: string | null;
  clearDrivingLicence: boolean;
}

export interface TruckAssignedDriver {
  truckId: string;
  truckCode: string;
  hasAssignedDriver: boolean;
  assignmentId: string | null;
  driverId: string | null;
  driverCode: string | null;
  fullName: string | null;
  phoneNumber: string | null;
  licenceStatus: DriverLicenceStatus | null;
  assignedAtUtc: string | null;
}

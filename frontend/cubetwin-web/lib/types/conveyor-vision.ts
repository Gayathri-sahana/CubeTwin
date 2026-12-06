import type { ParcelStatus } from "@/lib/types/parcel";

export const registrationMethods = ["MANUAL", "IMAGE"] as const;
export type RegistrationMethod = (typeof registrationMethods)[number];

export const measurementStatuses = [
  "PENDING",
  "ESTIMATED",
  "VERIFIED",
  "MANUAL",
] as const;
export type MeasurementStatus = (typeof measurementStatuses)[number];

export type BoundingBox = {
  label: string;
  confidence: number;
  x: number;
  y: number;
  width: number;
  height: number;
  isReferenceObject: boolean;
};

export type DetectionResult = {
  modelAvailable: boolean;
  modelUsed?: string | null;
  statusMessage: string;
  warnings?: string[];
  imageWidthPx: number;
  imageHeightPx: number;
  parcelBox: BoundingBox | null;
  referenceBox: BoundingBox | null;
  detections: BoundingBox[];
  metresPerPixel: number | null;
  estimatedLengthM: number | null;
  estimatedWidthM: number | null;
  estimatedHeightM: number | null;
  requiresManualHeight: boolean;
  confidenceScore: number | null;
  perspectiveCorrected: boolean;
};

export type ConveyorVisionParcel = {
  id: string;
  trackingNumber: string;
  name: string;
  category: string;
  description: string | null;
  destination: string;
  lengthM: number;
  widthM: number;
  heightM: number;
  weightKg: number;
  volumeCm3: number;
  volumeM3: number;
  fragile: boolean;
  truckId: string | null;
  deliverySequence: number | null;
  routeId: string | null;
  routeCode: string | null;
  routeName: string | null;
  routeStopId: string | null;
  routeStopSequence: number | null;
  routeStopName: string | null;
  status: ParcelStatus;
  registrationMethod: RegistrationMethod;
  measurementStatus: MeasurementStatus;
  aiDetected: boolean;
  imageReference: string | null;
  secondaryImageReference: string | null;
  confidenceScore: number | null;
  detectionResult: DetectionResult | null;
  readyForLoadPlanner: boolean;
  createdAtUtc: string;
  updatedAtUtc: string;
};

export type ConveyorVisionDashboard = {
  totalParcels: number;
  manualParcels: number;
  imageProcessedParcels: number;
  pendingVerificationCount: number;
  verifiedParcels: number;
  loadPlannerReadyCount: number;
  modelAvailable: boolean;
  modelStatusMessage: string;
  recentParcels: ConveyorVisionParcel[];
};

export type ManualParcelRegistrationInput = {
  name: string;
  category: string;
  description?: string;
  trackingNumber?: string;
  destination?: string;
  lengthM: number;
  widthM: number;
  heightM: number;
  weightKg: number;
  fragile: boolean;
  truckId?: string | null;
  routeId?: string | null;
  routeStopId?: string | null;
};

export type UpdateEstimatedDimensionsInput = {
  lengthM: number;
  widthM: number;
  heightM: number;
  weightKg: number;
  name?: string;
  category?: string;
  description?: string;
  fragile: boolean;
  syncRouteAssignment?: boolean;
  truckId?: string | null;
  routeId?: string | null;
  routeStopId?: string | null;
};

export type VerifyParcelMeasurementsInput = UpdateEstimatedDimensionsInput & {
  confirmVerification: boolean;
};

export type ProcessParcelImageInput = {
  referenceObjectType?: string;
  referenceWidthM?: number;
};

export type LoadingPlanStatus = "Draft" | "Confirmed" | "Dispatched";

export type GenerateLoadPlanRequest = {
  truckId: string;
  parcelIds?: string[];
  includeAllEligible: boolean;
  saveAsDraft: boolean;
};

export type LoadPlanItem = {
  id: string;
  parcelId: string;
  trackingNumber: string;
  destination: string;
  deliverySequence: number;
  fragile: boolean;
  loadingSequence: number;
  isPlaced: boolean;
  unplacedReason: string | null;
  positionXM: number;
  positionYM: number;
  positionZM: number;
  orientedLengthM: number;
  orientedWidthM: number;
  orientedHeightM: number;
  rotationYawDeg: number;
  weightKg: number;
  volumeM3: number;
};

export type LoadPlan = {
  id: string | null;
  planCode: string;
  isSaved: boolean;
  truckId: string;
  truckCode: string;
  registrationNumber: string;
  truckLengthM: number;
  truckWidthM: number;
  truckHeightM: number;
  status: LoadingPlanStatus;
  parcelCount: number;
  unplacedCount: number;
  totalWeightKg: number;
  maxWeightCapacityKg: number;
  remainingWeightCapacityKg: number;
  usedVolumeM3: number;
  truckVolumeM3: number;
  remainingVolumeM3: number;
  volumeUtilizationPct: number;
  weightUtilizationPct: number;
  createdAtUtc: string;
  updatedAtUtc: string;
  placedParcels: LoadPlanItem[];
  unplacedParcels: LoadPlanItem[];
};

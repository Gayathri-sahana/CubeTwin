export type DateRangePreset = "7d" | "30d" | "90d" | "all" | "custom";

export type ReportExportType =
  | "parcels"
  | "trucks"
  | "routes"
  | "loading-plans"
  | "alerts";

export type ReportExportFormat = "csv" | "json";

export type ReportSummaryResponse = {
  fromUtc: string | null;
  toUtc: string | null;
  generatedAtUtc: string;
  totalParcels: number;
  deliveredParcels: number;
  exceptionParcels: number;
  deliveryCompletionRatePct: number;
  deliveryExceptionRatePct: number;
  totalTrucks: number;
  availableTrucks: number;
  maintenanceTrucks: number;
  totalFleetWeightCapacityKg: number;
  activeAssignedWeightKg: number;
  fleetWeightUtilizationPct: number;
  confirmedOrDispatchedPlanCount: number;
  avgLoadPlanVolumeUtilizationPct: number | null;
  loadPlanPlacementSuccessRatePct: number | null;
  nonCancelledRouteCount: number;
  completedRouteCount: number;
  cancelledRouteCount: number;
  routeCompletionRatePct: number;
  completedStopCount: number;
  skippedStopCount: number;
  pendingStopCount: number;
  arrivedStopCount: number;
  stopCompletionRatePct: number;
  onTimeStopArrivalRatePct: number | null;
  imageParcelCount: number;
  verifiedImageParcelCount: number;
  visionVerificationRatePct: number;
  averageAiConfidencePct: number | null;
  totalAlertCount: number;
  activeAlertCount: number;
  resolvedAlertCount: number;
  dismissedAlertCount: number;
  meanTimeToResolveMinutes: number | null;
};

export type DailyParcelTrend = {
  date: string;
  intakeCount: number;
  deliveredStatusCount: number;
  exceptionStatusCount: number;
  totalWeightKg: number;
  totalVolumeM3: number;
};

export type BreakdownCount = {
  key: string;
  count: number;
  sharePct: number;
};

export type CategoryDistribution = {
  category: string;
  count: number;
  totalWeightKg: number;
  totalVolumeM3: number;
};

export type DestinationDistribution = {
  destination: string;
  count: number;
  deliveredCount: number;
  exceptionCount: number;
};

export type ParcelAnalyticsResponse = {
  fromUtc: string | null;
  toUtc: string | null;
  totalParcels: number;
  timestampNote: string;
  dailyIntakeTrends: DailyParcelTrend[];
  statusBreakdown: BreakdownCount[];
  categoryDistribution: CategoryDistribution[];
  destinationDistribution: DestinationDistribution[];
};

export type TruckUtilizationReport = {
  truckId: string;
  truckCode: string;
  truckType: string;
  status: string;
  maxWeightCapacityKg: number;
  activeAssignedWeightKg: number;
  remainingWeightCapacityKg: number;
  weightUtilizationPct: number;
  activeParcelCount: number;
  confirmedOrDispatchedPlanCount: number;
  avgPlanVolumeUtilizationPct: number | null;
  avgPlanWeightUtilizationPct: number | null;
};

export type RoutePerformanceReport = {
  routeId: string;
  routeCode: string;
  routeName: string;
  truckCode: string;
  status: string;
  totalStops: number;
  completedStops: number;
  skippedStops: number;
  pendingStops: number;
  arrivedStops: number;
  assignedParcelCount: number;
};

export type FleetUtilizationResponse = {
  fromUtc: string | null;
  toUtc: string | null;
  fleetWeightUtilizationPct: number;
  avgLoadPlanVolumeUtilizationPct: number | null;
  loadPlanPlacementSuccessRatePct: number | null;
  nonCancelledRouteCount: number;
  completedRouteCount: number;
  cancelledRouteCount: number;
  routeCompletionRatePct: number;
  stopCompletionRatePct: number;
  stopsWithTimingDataCount: number;
  onTimeStopArrivalRatePct: number | null;
  trucks: TruckUtilizationReport[];
  routes: RoutePerformanceReport[];
};

export type VisionVerificationFunnel = {
  totalImageParcels: number;
  pendingCount: number;
  estimatedCount: number;
  verifiedCount: number;
  verificationRatePct: number;
};

export type ConfidenceDistribution = {
  scoredParcelCount: number;
  unscoredImageParcelCount: number;
  averageConfidencePct: number | null;
  highConfidenceCount: number;
  mediumConfidenceCount: number;
  lowConfidenceCount: number;
};

export type VisionAlertsAnalyticsResponse = {
  fromUtc: string | null;
  toUtc: string | null;
  registrationMethodBreakdown: BreakdownCount[];
  verificationFunnel: VisionVerificationFunnel;
  confidenceDistribution: ConfidenceDistribution;
  totalAlerts: number;
  activeAlerts: number;
  resolvedAlerts: number;
  dismissedAlerts: number;
  meanTimeToResolveMinutes: number | null;
  alertSeverityBreakdown: BreakdownCount[];
  alertCategoryBreakdown: BreakdownCount[];
  alertStatusBreakdown: BreakdownCount[];
};

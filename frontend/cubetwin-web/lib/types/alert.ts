export const alertCategories = [
  "Parcel",
  "Truck",
  "Route",
  "Vision",
  "System",
] as const;

export type AlertCategory = (typeof alertCategories)[number];

export const alertSeverities = ["Critical", "High", "Medium", "Low"] as const;

export type AlertSeverity = (typeof alertSeverities)[number];

export const alertStatuses = [
  "New",
  "Acknowledged",
  "Assigned",
  "InProgress",
  "Resolved",
  "Dismissed",
] as const;

export type AlertStatus = (typeof alertStatuses)[number];

export const alertStatusLabels: Record<AlertStatus, string> = {
  New: "New",
  Acknowledged: "Acknowledged",
  Assigned: "Assigned",
  InProgress: "In Progress",
  Resolved: "Resolved",
  Dismissed: "Dismissed",
};

export const userRoles = [
  "SystemAdministrator",
  "OperationsSupervisor",
  "Dispatcher",
  "WarehouseOperator",
  "DeliveryDriver",
  "ManagementViewer",
] as const;

export type UserRole = (typeof userRoles)[number];

export const userRoleLabels: Record<UserRole, string> = {
  SystemAdministrator: "System Administrator",
  OperationsSupervisor: "Operations Supervisor",
  Dispatcher: "Dispatcher",
  WarehouseOperator: "Warehouse Operator",
  DeliveryDriver: "Delivery Driver",
  ManagementViewer: "Management / Viewer",
};

export const alertTypes = [
  "IncompleteParcelInformation",
  "ParcelDimensionDetectionFailed",
  "ParcelDimensionVerificationRequired",
  "ParcelProcessingFailed",
  "ParcelDeliveryException",
  "TruckWeightCapacityNearLimit",
  "RouteCancelledAfterDispatch",
  "RouteStopSkipped",
] as const;

export type AlertType = (typeof alertTypes)[number];

export const alertTypeLabels: Record<AlertType, string> = {
  IncompleteParcelInformation: "Incomplete Parcel Information",
  ParcelDimensionDetectionFailed: "Parcel Dimension Detection Failed",
  ParcelDimensionVerificationRequired: "Parcel Dimension Verification Required",
  ParcelProcessingFailed: "Parcel Processing Failed",
  ParcelDeliveryException: "Parcel Delivery Exception",
  TruckWeightCapacityNearLimit: "Truck Weight Capacity Near Limit",
  RouteCancelledAfterDispatch: "Route Cancelled After Dispatch",
  RouteStopSkipped: "Route Stop Skipped",
};

export const alertActions = [
  "Created",
  "Acknowledged",
  "Assigned",
  "Reassigned",
  "Started",
  "Resolved",
  "Dismissed",
  "Escalated",
] as const;

export type AlertAction = (typeof alertActions)[number];

export const alertActionLabels: Record<AlertAction, string> = {
  Created: "Alert Created",
  Acknowledged: "Acknowledged",
  Assigned: "Assigned",
  Reassigned: "Reassigned",
  Started: "Work Started",
  Resolved: "Resolved",
  Dismissed: "Dismissed",
  Escalated: "Escalated",
};

export function isActiveAlertStatus(status: AlertStatus): boolean {
  return (
    status === "New" ||
    status === "Acknowledged" ||
    status === "Assigned" ||
    status === "InProgress"
  );
}

// Matches backend AlertSummaryResponse (GET /api/alerts/summary)
export type AlertSummary = {
  totalCount: number;
  activeCount: number;
  newCount: number;
  acknowledgedCount: number;
  assignedCount: number;
  inProgressCount: number;
  resolvedCount: number;
  dismissedCount: number;
  criticalActiveCount: number;
  highActiveCount: number;
  mediumActiveCount: number;
  lowActiveCount: number;
};

// Matches backend AlertSummaryItemResponse (GET /api/alerts items)
export type AlertSummaryItem = {
  id: string;
  alertCode: string;
  category: AlertCategory;
  alertType: AlertType;
  severity: AlertSeverity;
  status: AlertStatus;
  title: string;
  message: string;
  dedupeKey: string | null;
  parcelId: string | null;
  parcelTrackingNumber: string | null;
  truckId: string | null;
  truckCode: string | null;
  routeId: string | null;
  routeCode: string | null;
  routeStopId: string | null;
  routeStopName: string | null;
  assignedToRole: UserRole | null;
  assignedToUserId: string | null;
  assignedToDisplayName: string | null;
  recipientRoles: UserRole[];
  escalationLevel: number;
  lastEscalatedAt: string | null;
  createdAt: string;
  updatedAt: string;
};

// Matches backend PagedResponse<T>
export type PagedResponse<T> = {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
};

// Matches backend AlertActivityHistoryResponse
export type AlertActivityHistory = {
  id: string;
  alertId: string;
  action: AlertAction;
  fromStatus: AlertStatus | null;
  toStatus: AlertStatus;
  actorRole: UserRole | null;
  actorUserId: string | null;
  actorDisplayName: string | null;
  targetRole: UserRole | null;
  targetUserId: string | null;
  notes: string | null;
  createdAt: string;
};

// Matches backend AlertDetailResponse (GET /api/alerts/{id})
export type AlertDetail = AlertSummaryItem & {
  createdByUserId: string | null;
  createdByRole: UserRole | null;
  acknowledgedAt: string | null;
  acknowledgedByUserId: string | null;
  acknowledgedByRole: UserRole | null;
  startedAt: string | null;
  resolvedAt: string | null;
  resolvedByUserId: string | null;
  resolvedByRole: UserRole | null;
  resolutionNotes: string | null;
  dismissedAt: string | null;
  dismissedByUserId: string | null;
  dismissedByRole: UserRole | null;
  dismissalReason: string | null;
  activityHistory: AlertActivityHistory[];
};

export type AlertQueryParams = {
  category?: AlertCategory;
  alertType?: AlertType;
  severity?: AlertSeverity;
  status?: AlertStatus;
  recipientRole?: UserRole;
  assignedToRole?: UserRole;
  activeOnly?: boolean;
  search?: string;
  page?: number;
  pageSize?: number;
};

export type AlertActionInput = {
  actorRole?: UserRole;
  actorDisplayName?: string;
  notes?: string;
};

export type AssignAlertInput = {
  assignedToRole: UserRole;
  assignedToDisplayName?: string;
  actorRole?: UserRole;
  actorDisplayName?: string;
  notes?: string;
};

export type ResolveAlertInput = {
  resolutionNotes: string;
  actorRole?: UserRole;
  actorDisplayName?: string;
};

export type DismissAlertInput = {
  dismissalReason: string;
  actorRole?: UserRole;
  actorDisplayName?: string;
};

export type EscalateAlertInput = {
  escalateToRole?: UserRole;
  actorRole?: UserRole;
  actorDisplayName?: string;
  notes?: string;
};

// Matches backend AlertNotificationResponse (GET /api/notifications items)
export type AlertNotification = {
  id: string;
  alertId: string;
  alertCode: string;
  alertSeverity: AlertSeverity;
  alertStatus: AlertStatus;
  recipientRole: UserRole;
  recipientUserId: string | null;
  title: string;
  message: string;
  isRead: boolean;
  createdAt: string;
  readAt: string | null;
};

// Matches backend UnreadCountResponse (GET /api/notifications/unread-count)
export type UnreadCountResponse = {
  role: UserRole | null;
  unreadCount: number;
};

// Matches backend MarkAllReadResponse (POST /api/notifications/read-all)
export type MarkAllReadResponse = {
  role: UserRole | null;
  updatedCount: number;
};

export type NotificationQueryParams = {
  role?: UserRole;
  unreadOnly?: boolean;
  page?: number;
  pageSize?: number;
};

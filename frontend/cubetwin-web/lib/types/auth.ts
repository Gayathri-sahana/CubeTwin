import type { UserRole } from "@/lib/types/alert";

export type AppRole = "Administrator" | "OperationsStaff" | "Driver";

export type OperationsDesignation = "Supervisor" | "Operator";

export type CurrentUser = {
  id: string;
  email: string;
  role: AppRole;
  operationsDesignation: OperationsDesignation | null;
  driverId: string | null;
  mustSetPassword: boolean;
  lastLoginAt: string | null;
  effectiveAlertRole: UserRole;
};

export type AdminUserSummary = {
  id: string;
  email: string;
  role: AppRole;
  operationsDesignation: OperationsDesignation | null;
  driverId: string | null;
  driverCode: string | null;
  driverFullName: string | null;
  driverIsActive: boolean | null;
  isActive: boolean;
  mustSetPassword: boolean;
  emailConfirmed: boolean;
  lastLoginAt: string | null;
  createdAt: string;
};

export type AdminUserDetail = AdminUserSummary & {
  isLockedOut: boolean;
  lockoutEnd: string | null;
  effectiveAlertRole: UserRole;
};

export type AdminInvitationResponse = {
  user: AdminUserDetail;
  invitationUrl: string | null;
  expiresAtUtc: string;
};

export type InviteUserInput = {
  email: string;
  role: AppRole;
  operationsDesignation?: OperationsDesignation | null;
  driverId?: string | null;
};

export type UpdateUserAccountInput = {
  role: AppRole;
  operationsDesignation?: OperationsDesignation | null;
  driverId?: string | null;
  email?: string | null;
};

export type PagedAdminUsers = {
  items: AdminUserSummary[];
  page: number;
  pageSize: number;
  totalCount: number;
};

export type DriverPortalProfile = {
  driverId: string;
  driverCode: string;
  fullName: string;
  phoneNumber: string | null;
  licenceExpiryDate: string | null;
  licenceStatus: string;
  isActive: boolean;
};

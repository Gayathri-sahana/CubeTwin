import test from "node:test";
import assert from "node:assert/strict";
import {
  canAccessRoute,
  formatRoleBadge,
  getDefaultHomePath,
  getNotificationAlertHref,
  parseInvitationFragment,
  resolvePostLoginPath,
} from "./auth-helpers.ts";

test("parseInvitationFragment parses valid #email and #token values", () => {
  const parsed = parseInvitationFragment(
    "#email=driver%2B1%40example.test&token=abc%2F123%3D%3D",
  );
  assert.deepEqual(parsed, {
    email: "driver+1@example.test",
    token: "abc/123==",
  });
});

test("parseInvitationFragment rejects empty or incomplete fragments", () => {
  assert.equal(parseInvitationFragment(""), null);
  assert.equal(parseInvitationFragment("#"), null);
  assert.equal(parseInvitationFragment("#email=a@b.com"), null);
  assert.equal(parseInvitationFragment("#token=xyz"), null);
});

test("role route access and landing paths enforce RBAC UX boundaries", () => {
  const admin = {
    id: "1",
    email: "admin@example.test",
    role: "Administrator",
    operationsDesignation: null,
    driverId: null,
    mustSetPassword: false,
    lastLoginAt: null,
    effectiveAlertRole: "SystemAdministrator",
  };
  const supervisor = {
    ...admin,
    role: "OperationsStaff",
    operationsDesignation: "Supervisor",
    effectiveAlertRole: "OperationsSupervisor",
  };
  const operator = {
    ...admin,
    role: "OperationsStaff",
    operationsDesignation: "Operator",
    effectiveAlertRole: "WarehouseOperator",
  };
  const driver = {
    ...admin,
    role: "Driver",
    driverId: "drv-1",
    effectiveAlertRole: "DeliveryDriver",
  };

  assert.equal(getDefaultHomePath(null), "/login");
  assert.equal(getDefaultHomePath(admin), "/");
  assert.equal(getDefaultHomePath(driver), "/driver");

  assert.equal(canAccessRoute(null, "/parcels"), false);
  assert.equal(canAccessRoute(null, "/login"), true);
  assert.equal(canAccessRoute(null, "/accept-invite"), true);

  assert.equal(canAccessRoute(admin, "/admin/users"), true);
  assert.equal(canAccessRoute(supervisor, "/admin/users"), false);
  assert.equal(canAccessRoute(operator, "/admin/users"), false);
  assert.equal(canAccessRoute(driver, "/admin/users"), false);

  assert.equal(canAccessRoute(driver, "/driver"), true);
  assert.equal(canAccessRoute(driver, "/notifications"), true);
  assert.equal(canAccessRoute(driver, "/parcels"), false);
  assert.equal(canAccessRoute(driver, "/routes"), false);

  assert.equal(canAccessRoute(operator, "/driver"), false);
  assert.equal(canAccessRoute(operator, "/parcels"), true);
  assert.equal(canAccessRoute(supervisor, "/driver"), true);

  assert.equal(formatRoleBadge(admin), "Administrator");
  assert.equal(formatRoleBadge(supervisor), "Operations · Supervisor");
  assert.equal(formatRoleBadge(operator), "Operations · Operator");
  assert.equal(formatRoleBadge(driver), "Driver");
});

test("resolvePostLoginPath preserves safe role-allowed ?next= destinations and rejects unsafe or disallowed paths", () => {
  const admin = {
    id: "1",
    email: "admin@example.test",
    role: "Administrator",
    operationsDesignation: null,
    driverId: null,
    mustSetPassword: false,
    lastLoginAt: null,
    effectiveAlertRole: "SystemAdministrator",
  };
  const operator = {
    ...admin,
    role: "OperationsStaff",
    operationsDesignation: "Operator",
    effectiveAlertRole: "WarehouseOperator",
  };
  const driver = {
    ...admin,
    role: "Driver",
    driverId: "drv-1",
    effectiveAlertRole: "DeliveryDriver",
  };

  // Valid internal paths allowed for the role
  assert.equal(resolvePostLoginPath(admin, "/parcels"), "/parcels");
  assert.equal(resolvePostLoginPath(admin, "/admin/users?role=Driver"), "/admin/users?role=Driver");
  assert.equal(resolvePostLoginPath(operator, "/parcels?status=Pending"), "/parcels?status=Pending");
  assert.equal(resolvePostLoginPath(driver, "/notifications"), "/notifications");

  // Absent or empty next falls back to default role home
  assert.equal(resolvePostLoginPath(admin, null), "/");
  assert.equal(resolvePostLoginPath(driver, ""), "/driver");

  // Disallowed routes for the role fall back to default role home
  assert.equal(resolvePostLoginPath(operator, "/admin/users"), "/");
  assert.equal(resolvePostLoginPath(operator, "/driver"), "/");
  assert.equal(resolvePostLoginPath(driver, "/parcels"), "/driver");
  assert.equal(resolvePostLoginPath(driver, "/alerts/123"), "/driver");

  // External, protocol-relative, backslash, and auth-loop paths are rejected
  assert.equal(resolvePostLoginPath(admin, "https://evil.example/phish"), "/");
  assert.equal(resolvePostLoginPath(admin, "//evil.example/phish"), "/");
  assert.equal(resolvePostLoginPath(admin, "/\\evil.example"), "/");
  assert.equal(resolvePostLoginPath(admin, "parcels"), "/");
  assert.equal(resolvePostLoginPath(admin, "/login"), "/");
  assert.equal(resolvePostLoginPath(admin, "/login?next=/parcels"), "/");
  assert.equal(resolvePostLoginPath(driver, "/accept-invite"), "/driver");
});

test("getNotificationAlertHref returns alert link for operational roles and null for Driver", () => {
  const admin = {
    id: "1",
    email: "admin@example.test",
    role: "Administrator",
    operationsDesignation: null,
    driverId: null,
    mustSetPassword: false,
    lastLoginAt: null,
    effectiveAlertRole: "SystemAdministrator",
  };
  const supervisor = {
    ...admin,
    role: "OperationsStaff",
    operationsDesignation: "Supervisor",
    effectiveAlertRole: "OperationsSupervisor",
  };
  const operator = {
    ...admin,
    role: "OperationsStaff",
    operationsDesignation: "Operator",
    effectiveAlertRole: "WarehouseOperator",
  };
  const driver = {
    ...admin,
    role: "Driver",
    driverId: "drv-1",
    effectiveAlertRole: "DeliveryDriver",
  };

  assert.equal(getNotificationAlertHref(admin, "abc-123"), "/alerts/abc-123");
  assert.equal(getNotificationAlertHref(supervisor, "abc-123"), "/alerts/abc-123");
  assert.equal(getNotificationAlertHref(operator, "abc-123"), "/alerts/abc-123");
  assert.equal(getNotificationAlertHref(driver, "abc-123"), null);
  assert.equal(getNotificationAlertHref(null, "abc-123"), null);
});

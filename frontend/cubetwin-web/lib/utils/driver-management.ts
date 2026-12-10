import type {
  DriverAvailabilityStatus,
  DriverLicenceStatus,
  DriverSummary,
} from "@/lib/types/driver";

export function getSelectableDriversForTruck(
  drivers: DriverSummary[],
  currentTruckId?: string | null
): DriverSummary[] {
  return drivers.filter((driver) => {
    if (!driver.isActive) return false;
    if (driver.licenceStatus === "Expired") return false;
    if (!driver.currentAssignment) return true;
    return currentTruckId ? driver.currentAssignment.truckId === currentTruckId : false;
  });
}

export function filterDrivers(
  drivers: DriverSummary[],
  availabilityFilter: DriverAvailabilityStatus | "All",
  search: string
): DriverSummary[] {
  const term = search.trim().toLowerCase();
  return drivers.filter((driver) => {
    if (availabilityFilter !== "All" && driver.availabilityStatus !== availabilityFilter) {
      return false;
    }
    if (!term) return true;

    const assignedTruckCode = driver.currentAssignment?.truckCode?.toLowerCase() ?? "";
    const assignedReg = driver.currentAssignment?.registrationNumber?.toLowerCase() ?? "";
    return (
      driver.driverCode.toLowerCase().includes(term) ||
      driver.fullName.toLowerCase().includes(term) ||
      (driver.phoneNumber ?? "").toLowerCase().includes(term) ||
      assignedTruckCode.includes(term) ||
      assignedReg.includes(term)
    );
  });
}

export function getDriverAvailabilityBadge(status: DriverAvailabilityStatus): {
  label: string;
  className: string;
} {
  switch (status) {
    case "Available":
      return {
        label: "Available",
        className: "border-emerald-200 bg-emerald-50 text-emerald-700",
      };
    case "Assigned":
      return {
        label: "Assigned",
        className: "border-blue-200 bg-blue-50 text-blue-700",
      };
    case "Inactive":
      return {
        label: "Inactive",
        className: "border-slate-200 bg-slate-100 text-slate-600",
      };
  }
}

export function getLicenceStatusBadge(status: DriverLicenceStatus): {
  label: string;
  className: string;
} {
  switch (status) {
    case "Valid":
      return {
        label: "Valid",
        className: "border-emerald-200 bg-emerald-50 text-emerald-700",
      };
    case "ExpiringSoon":
      return {
        label: "Expiring Soon",
        className: "border-amber-200 bg-amber-50 text-amber-800",
      };
    case "Expired":
      return {
        label: "Expired",
        className: "border-red-200 bg-red-50 text-red-700",
      };
    case "NotProvided":
      return {
        label: "Not Provided",
        className: "border-slate-200 bg-slate-50 text-slate-600",
      };
  }
}

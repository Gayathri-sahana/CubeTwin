import type {
  ControlTowerException,
  ControlTowerSeverity,
} from "../types/control-tower";

export const CONTROL_TOWER_DEFAULT_CATEGORIES = [
  "Parcel Operations",
  "Conveyor Vision",
  "Load Planning",
  "Fleet & Capacity",
  "Route Operations",
] as const;

export const CONTROL_TOWER_ENTITY_TYPES = [
  "Parcel",
  "Truck",
  "LoadingPlan",
  "Route",
  "Alert",
] as const;

export type CorrelatedAlertTag = {
  alertCode: string;
  severity: string;
  status: string;
  categoryAndType: string;
};

const CORRELATED_ALERT_REGEX =
  /\[Active Alert ([^|\]]+)\s*\|\s*([^|\]]+)\s*\|\s*([^|\]]+)\s*\|\s*([^\]]+)\]/g;

/**
 * Extracts structured active alert tags appended to exception RootCause by backend alert correlation.
 */
export function parseCorrelatedAlertTags(
  rootCause: string | null | undefined,
): CorrelatedAlertTag[] {
  if (!rootCause) return [];
  const tags: CorrelatedAlertTag[] = [];
  for (const match of rootCause.matchAll(CORRELATED_ALERT_REGEX)) {
    tags.push({
      alertCode: match[1].trim(),
      severity: match[2].trim(),
      status: match[3].trim(),
      categoryAndType: match[4].trim(),
    });
  }
  return tags;
}

export function formatEntityTypeLabel(entityType: string): string {
  switch (entityType) {
    case "LoadingPlan":
      return "Loading Plan";
    default:
      return entityType;
  }
}

export function getAvailableControlTowerCategories(
  exceptions: ControlTowerException[],
): string[] {
  const set = new Set<string>(CONTROL_TOWER_DEFAULT_CATEGORIES);
  for (const ex of exceptions) {
    if (ex.category) set.add(ex.category);
  }
  return Array.from(set);
}

/**
 * Applies severity, category, entityType, and text search filters to Control Tower exceptions.
 */
export function filterControlTowerExceptions(
  exceptions: ControlTowerException[],
  filters: {
    severity?: ControlTowerSeverity | "";
    category?: string;
    entityType?: string;
    searchQuery?: string;
  },
): ControlTowerException[] {
  const sev = filters.severity ?? "";
  const cat = (filters.category ?? "").trim().toLowerCase();
  const et = (filters.entityType ?? "").trim().toLowerCase();
  const term = (filters.searchQuery ?? "").trim().toLowerCase();

  return exceptions.filter((ex) => {
    if (sev && ex.severity !== sev) return false;
    if (cat && ex.category.toLowerCase() !== cat) return false;
    if (et && ex.entityType.toLowerCase() !== et) return false;
    if (!term) return true;
    return (
      ex.entityDisplayName.toLowerCase().includes(term) ||
      ex.summary.toLowerCase().includes(term) ||
      ex.ruleCode.toLowerCase().includes(term) ||
      ex.rootCause.toLowerCase().includes(term) ||
      ex.category.toLowerCase().includes(term) ||
      ex.entityType.toLowerCase().includes(term)
    );
  });
}

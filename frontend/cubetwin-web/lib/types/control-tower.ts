export const controlTowerSeverities = [
  "Critical",
  "High",
  "Warning",
  "Info",
] as const;

export type ControlTowerSeverity = (typeof controlTowerSeverities)[number];

export type ControlTowerAction = {
  title: string;
  description: string;
  route: string;
  isAdvisory: boolean;
};

export type ControlTowerException = {
  id: string;
  ruleCode: string;
  severity: ControlTowerSeverity;
  category: string;
  entityType: string;
  entityId: string;
  entityDisplayName: string;
  summary: string;
  rootCause: string;
  impactAssessment: string;
  recommendedAction: string;
  recommendedActions: ControlTowerAction[];
  detectedAtUtc: string;
  relatedModule: string;
  relatedRoute: string;
};

export type ControlTowerOperationalBrief = {
  overallHealthStatus: string;
  healthSummary: string;
  criticalIssues: string[];
  highPriorityIssues: string[];
  importantWarnings: string[];
  mostAffectedAreas: string[];
  recommendedPriorities: string[];
  generatedAtUtc: string;
};

export type ControlTowerLlmReferencedException = {
  exceptionId: string;
  ruleCode: string;
  entityId: string;
};

export type ControlTowerLlmInsight = {
  executiveSummary: string;
  keyInsights: string[];
  commonBottlenecks: string[];
  recommendedActions: string[];
  referencedExceptions: ControlTowerLlmReferencedException[];
  provider: string;
  model: string;
  isLlmGenerated: boolean;
  generatedAtUtc: string;
};

export type ControlTowerOverview = {
  overallHealthStatus: string;
  totalExceptions: number;
  criticalCount: number;
  highCount: number;
  warningCount: number;
  infoCount: number;
  affectedParcelCount: number;
  affectedTruckCount: number;
  affectedLoadingPlanCount: number;
  operationalBrief: ControlTowerOperationalBrief;
  llmInsight: ControlTowerLlmInsight | null;
  mostAffectedAreas: string[];
  recommendedPriorities: string[];
  analyzedAtUtc: string;
};

export type ControlTowerExceptionFilters = {
  severity?: ControlTowerSeverity | "";
  category?: string;
  entityType?: string;
};

export type ControlTowerExplainExceptionResponse = {
  exceptionId: string;
  ruleCode: string;
  entityId: string;
  entityDisplayName: string;
  urgency: string;
  confirmedFacts: string[];
  potentialImpacts: string[];
  rootCauseAnalysis: string;
  operationalImpact: string;
  recommendedResolution: string[];
  provider: string;
  model: string;
  isLlmGenerated: boolean;
  generatedAtUtc: string;
};

export type ControlTowerConversationMessage = {
  role: "user" | "assistant";
  content: string;
};

export type ControlTowerAskRequest = {
  question: string;
  history?: ControlTowerConversationMessage[];
};

export type ControlTowerAskResponse = {
  answer: string;
  supportingFacts: string[];
  unavailableDataNotes: string[];
  referencedExceptionIds: string[];
  referencedEntityIds: string[];
  suggestedRoutes: string[];
  provider: string;
  model: string;
  isLlmGenerated: boolean;
  generatedAtUtc: string;
};

export type ControlTowerContextRecommendation = {
  id: string;
  priorityTier: "Urgent" | "Optimization" | string;
  title: string;
  rationale: string;
  actionableSteps: string[];
  affectedEntityIds: string[];
  affectedEntities: string[];
  relevantExceptionIds: string[];
  targetModule: string;
  targetRoute: string;
  isAdvisory: boolean;
};

export type ControlTowerRecommendationsResponse = {
  urgentRecommendations: ControlTowerContextRecommendation[];
  optimizationSuggestions: ControlTowerContextRecommendation[];
  provider: string;
  model: string;
  isLlmGenerated: boolean;
  generatedAtUtc: string;
};

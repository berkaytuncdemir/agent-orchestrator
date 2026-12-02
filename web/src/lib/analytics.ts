import type { AgentRole, AgentStep, CircuitBreakerTrippedEvent, WorkflowDetail } from '../api/types';

/** Roles that call the LLM, in the fixed order the categorical palette was validated for. */
export const LLM_ROLES = ['Orchestrator', 'Researcher', 'Architect', 'Critic'] as const satisfies readonly AgentRole[];
export type LlmRole = (typeof LLM_ROLES)[number];

export interface RoleTotals {
  role: LlmRole;
  promptTokens: number;
  completionTokens: number;
  totalTokens: number;
  costUsd: number;
  latencyMs: number;
  steps: number;
}

export interface StepLatency {
  stepId: string;
  label: string;
  title: string;
  role: AgentRole;
  latencyMs: number;
  totalTokens: number;
  costUsd: number;
}

export interface WorkflowAnalytics {
  totalTokens: number;
  promptTokens: number;
  completionTokens: number;
  costUsd: number;
  latencyMs: number;
  revisions: number;
  breakerTrips: number;
  completedSteps: number;
  totalSteps: number;
  byRole: RoleTotals[];
  steps: StepLatency[];
}

function shortLabel(step: AgentStep): string {
  switch (step.kind) {
    case 'Planning':
      return 'plan';
    case 'Synthesis':
      return 'sentez';
    case 'Review': {
      return `${step.taskKey ?? 'r'}·i${step.iteration}`;
    }
    case 'Task':
      return step.taskKey ?? `#${step.sequence}`;
  }
}

/**
 * Derives the analytics view from the live workflow projection, so charts move with every
 * telemetry event instead of polling `/metrics`.
 */
export function computeAnalytics(workflow: WorkflowDetail, trips: Record<string, CircuitBreakerTrippedEvent>): WorkflowAnalytics {
  const byRole = new Map<LlmRole, RoleTotals>(
    LLM_ROLES.map((role) => [
      role,
      { role, promptTokens: 0, completionTokens: 0, totalTokens: 0, costUsd: 0, latencyMs: 0, steps: 0 },
    ]),
  );

  // Review steps are attributed to their parent task in titles, but parent lookups are only
  // needed for labels, so a map of task keys is enough.
  const parentKey = new Map(workflow.steps.filter((s) => s.kind === 'Task').map((s) => [s.id, s.taskKey]));

  const steps: StepLatency[] = [];
  for (const step of [...workflow.steps].sort((a, b) => a.sequence - b.sequence)) {
    const totals = byRole.get(step.role as LlmRole);
    if (totals) {
      totals.promptTokens += step.usage.promptTokens;
      totals.completionTokens += step.usage.completionTokens;
      totals.totalTokens += step.usage.totalTokens;
      totals.costUsd += step.usage.estimatedCostUsd;
      totals.latencyMs += step.totalLatencyMs;
      totals.steps += 1;
    }
    if (step.totalLatencyMs > 0 || step.usage.totalTokens > 0) {
      const withKey =
        step.kind === 'Review' && step.parentStepId ? { ...step, taskKey: parentKey.get(step.parentStepId) ?? null } : step;
      steps.push({
        stepId: step.id,
        label: shortLabel(withKey),
        title: step.title,
        role: step.role,
        latencyMs: step.totalLatencyMs,
        totalTokens: step.usage.totalTokens,
        costUsd: step.usage.estimatedCostUsd,
      });
    }
  }

  const tasks = workflow.steps.filter((s) => s.kind === 'Task');
  const tripCount = new Set([...Object.keys(trips), ...tasks.filter((t) => t.circuitBreakerTripped).map((t) => t.id)]).size;

  return {
    totalTokens: workflow.totalUsage.totalTokens,
    promptTokens: workflow.totalUsage.promptTokens,
    completionTokens: workflow.totalUsage.completionTokens,
    costUsd: workflow.totalUsage.estimatedCostUsd,
    latencyMs: workflow.totalLatencyMs,
    revisions: tasks.reduce((sum, t) => sum + t.revisionCount, 0),
    breakerTrips: tripCount,
    completedSteps: workflow.steps.filter((s) => s.status === 'Completed').length,
    totalSteps: workflow.steps.length,
    byRole: [...byRole.values()],
    steps,
  };
}

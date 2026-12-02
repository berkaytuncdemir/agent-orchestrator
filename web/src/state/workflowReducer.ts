import type {
  AgentMessage,
  AgentStep,
  CircuitBreakerTrippedEvent,
  TokenUsage,
  WorkflowDetail,
  WorkflowEvent,
} from '../api/types';

/**
 * Client-side projection of one workflow: the last REST snapshot patched by SignalR events.
 * Every transition is idempotent so that a snapshot followed by a replay of buffered events
 * converges on the same state as a live stream would.
 */
export interface WorkflowState {
  workflowId: string | null;
  workflow: WorkflowDetail | null;
  /** Messages ordered by `sequence`, without duplicates. */
  messages: AgentMessage[];
  /** Highest message sequence applied; the `afterSequence` cursor for catch-up sync. */
  lastSequence: number;
  /** Circuit-breaker trips keyed by step id (the snapshot only carries a boolean). */
  trips: Record<string, CircuitBreakerTrippedEvent>;
  lastEventAtUtc: string | null;
}

export type WorkflowAction =
  | { type: 'select'; workflowId: string | null }
  | { type: 'snapshot'; workflow: WorkflowDetail; messages: AgentMessage[] }
  | { type: 'messages'; workflowId: string; messages: AgentMessage[] }
  | { type: 'event'; event: WorkflowEvent; replay: boolean };

export const initialWorkflowState: WorkflowState = {
  workflowId: null,
  workflow: null,
  messages: [],
  lastSequence: 0,
  trips: {},
  lastEventAtUtc: null,
};

const ZERO_USAGE: TokenUsage = { promptTokens: 0, completionTokens: 0, totalTokens: 0, estimatedCostUsd: 0 };

function addUsage(a: TokenUsage, b: TokenUsage): TokenUsage {
  return {
    promptTokens: a.promptTokens + b.promptTokens,
    completionTokens: a.completionTokens + b.completionTokens,
    totalTokens: a.totalTokens + b.totalTokens,
    estimatedCostUsd: Math.round((a.estimatedCostUsd + b.estimatedCostUsd) * 1e6) / 1e6,
  };
}

function mergeMessages(existing: AgentMessage[], incoming: AgentMessage[]): AgentMessage[] {
  if (incoming.length === 0) {
    return existing;
  }
  const bySequence = new Map<number, AgentMessage>();
  for (const message of existing) {
    bySequence.set(message.sequence, message);
  }
  let changed = false;
  for (const message of incoming) {
    if (!bySequence.has(message.sequence)) {
      bySequence.set(message.sequence, message);
      changed = true;
    }
  }
  return changed ? [...bySequence.values()].sort((a, b) => a.sequence - b.sequence) : existing;
}

function updateStep(workflow: WorkflowDetail, stepId: string, update: (step: AgentStep) => AgentStep): WorkflowDetail {
  const index = workflow.steps.findIndex((step) => step.id === stepId);
  const current = workflow.steps[index];
  if (!current) {
    return workflow;
  }
  const steps = [...workflow.steps];
  steps[index] = update(current);
  return { ...workflow, steps };
}

/** Applies the effect of new messages on step outputs (work, review, plan and synthesis results). */
function applyMessagesToSteps(workflow: WorkflowDetail, messages: AgentMessage[]): WorkflowDetail {
  let next = workflow;
  for (const message of messages) {
    if (!message.stepId || (message.type !== 'Output' && message.type !== 'Review')) {
      continue;
    }
    // Every recorded output (work, review, plan, synthesis) is one attempt on the backend.
    next = updateStep(next, message.stepId, (step) => ({
      ...step,
      output: message.content,
      attemptCount: step.attemptCount + 1,
    }));
    if (message.type === 'Output' && message.to === 'Human' && workflow.status === 'Synthesizing') {
      next = { ...next, finalOutput: message.content };
    }
  }
  return next;
}

function createStepFromEvent(event: Extract<WorkflowEvent, { type: 'step.created' }>, maxRevisions: number): AgentStep {
  return {
    id: event.stepId,
    sequence: event.sequence,
    kind: event.kind,
    role: event.role,
    title: event.title,
    instruction: '',
    taskKey: event.taskKey,
    parentStepId: event.parentStepId,
    iteration: event.iteration,
    dependsOn: event.dependsOn,
    status: 'Idle',
    requiresHumanApproval: event.requiresHumanApproval,
    revisionCount: 0,
    maxRevisions,
    humanRevisionCount: 0,
    circuitBreakerTripped: false,
    attemptCount: 0,
    output: null,
    lastFeedback: null,
    errorMessage: null,
    usage: ZERO_USAGE,
    totalLatencyMs: 0,
    createdAtUtc: event.occurredAtUtc,
    startedAtUtc: null,
    completedAtUtc: null,
  };
}

function applyEvent(state: WorkflowState, event: WorkflowEvent, replay: boolean): WorkflowState {
  const workflow = state.workflow;
  if (!workflow || event.workflowRunId !== workflow.id) {
    return state;
  }

  const base = { ...state, lastEventAtUtc: event.occurredAtUtc };

  switch (event.type) {
    case 'workflow.created':
      return base;

    case 'workflow.status_changed': {
      const terminal = event.to === 'Completed' || event.to === 'Failed' || event.to === 'Cancelled';
      return {
        ...base,
        workflow: {
          ...workflow,
          status: event.to,
          pendingApprovalStepId: event.to === 'AwaitingApproval' ? workflow.pendingApprovalStepId : null,
          failureReason: event.to === 'Failed' ? (event.reason ?? workflow.failureReason) : workflow.failureReason,
          completedAtUtc: terminal ? event.occurredAtUtc : workflow.completedAtUtc,
          startedAtUtc: workflow.startedAtUtc ?? (event.to === 'Planning' ? event.occurredAtUtc : null),
        },
      };
    }

    case 'step.created': {
      if (workflow.steps.some((s) => s.id === event.stepId)) {
        return base;
      }
      const steps = [...workflow.steps, createStepFromEvent(event, workflow.policy.maxRevisions)].sort(
        (a, b) => a.sequence - b.sequence,
      );
      return { ...base, workflow: { ...workflow, steps } };
    }

    case 'step.status_changed': {
      const done = event.to === 'Completed' || event.to === 'Failed' || event.to === 'Skipped';
      return {
        ...base,
        workflow: updateStep(workflow, event.stepId, (step) => ({
          ...step,
          status: event.to,
          revisionCount: Math.max(step.revisionCount, event.revisionCount),
          startedAtUtc: step.startedAtUtc ?? (event.to === 'Thinking' || event.to === 'Reviewing' ? event.occurredAtUtc : null),
          completedAtUtc: done ? event.occurredAtUtc : step.completedAtUtc,
        })),
      };
    }

    case 'message.recorded': {
      const messages = mergeMessages(state.messages, [event.message]);
      if (messages === state.messages) {
        return base;
      }
      return {
        ...base,
        messages,
        lastSequence: Math.max(state.lastSequence, event.message.sequence),
        workflow: applyMessagesToSteps(workflow, [event.message]),
      };
    }

    case 'telemetry.token_usage': {
      // Absolute run totals are always safe to apply; per-step increments are skipped on replay
      // because the snapshot fetched during the outage already contains them.
      const totalUsage = event.runTotal.totalTokens >= workflow.totalUsage.totalTokens ? event.runTotal : workflow.totalUsage;
      if (replay) {
        return { ...base, workflow: { ...workflow, totalUsage } };
      }
      const updated = updateStep(workflow, event.stepId, (step) => ({
        ...step,
        usage: addUsage(step.usage, event.usage),
        totalLatencyMs: step.totalLatencyMs + event.latencyMs,
      }));
      return {
        ...base,
        workflow: { ...updated, totalUsage, totalLatencyMs: workflow.totalLatencyMs + event.latencyMs },
      };
    }

    case 'approval.requested':
      return {
        ...base,
        workflow: {
          ...updateStep(workflow, event.stepId, (step) => ({
            ...step,
            status: 'AwaitingApproval',
            output: event.output ?? step.output,
            circuitBreakerTripped: step.circuitBreakerTripped || event.circuitBreakerTripped,
          })),
          pendingApprovalStepId: event.stepId,
        },
      };

    case 'approval.resolved':
      return {
        ...base,
        workflow: {
          ...updateStep(workflow, event.stepId, (step) => ({
            ...step,
            lastFeedback: event.feedback ?? step.lastFeedback,
            humanRevisionCount: step.humanRevisionCount + (event.decision === 'Revise' && !replay ? 1 : 0),
          })),
          pendingApprovalStepId: workflow.pendingApprovalStepId === event.stepId ? null : workflow.pendingApprovalStepId,
        },
      };

    case 'circuit_breaker.tripped':
      return {
        ...base,
        trips: { ...state.trips, [event.stepId]: event },
        workflow: updateStep(workflow, event.stepId, (step) => ({ ...step, circuitBreakerTripped: true })),
      };
  }
}

export function workflowReducer(state: WorkflowState, action: WorkflowAction): WorkflowState {
  switch (action.type) {
    case 'select':
      return action.workflowId === state.workflowId ? state : { ...initialWorkflowState, workflowId: action.workflowId };

    case 'snapshot': {
      if (action.workflow.id !== state.workflowId) {
        return state;
      }
      // The snapshot is authoritative for steps and totals; messages are merged so that a
      // catch-up (afterSequence) fetch extends the history instead of replacing it.
      const sameRun = state.workflow?.id === action.workflow.id;
      const messages = mergeMessages(sameRun ? state.messages : [], action.messages);
      const lastSequence = Math.max(
        sameRun ? state.lastSequence : 0,
        action.workflow.lastMessageSequence,
        messages.at(-1)?.sequence ?? 0,
      );
      return { ...state, workflow: action.workflow, messages, lastSequence };
    }

    case 'messages': {
      if (action.workflowId !== state.workflowId || !state.workflow) {
        return state;
      }
      const messages = mergeMessages(state.messages, action.messages);
      return {
        ...state,
        messages,
        lastSequence: Math.max(state.lastSequence, messages.at(-1)?.sequence ?? 0),
      };
    }

    case 'event':
      return applyEvent(state, action.event, action.replay);
  }
}

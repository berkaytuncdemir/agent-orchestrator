// Wire contracts of the ASP.NET Core API. The backend serialises JSON in camelCase with enums as
// strings, so every enum is modelled as a string-literal union.

export const AGENT_ROLES = ['Orchestrator', 'Researcher', 'Architect', 'Critic', 'Human', 'System'] as const;
export type AgentRole = (typeof AGENT_ROLES)[number];

export const STEP_KINDS = ['Planning', 'Task', 'Review', 'Synthesis'] as const;
export type AgentStepKind = (typeof STEP_KINDS)[number];

export const STEP_STATUSES = ['Idle', 'Thinking', 'Reviewing', 'AwaitingApproval', 'Completed', 'Failed', 'Skipped'] as const;
export type AgentStepStatus = (typeof STEP_STATUSES)[number];

export const WORKFLOW_STATUSES = [
  'Pending',
  'Planning',
  'Running',
  'AwaitingApproval',
  'Synthesizing',
  'Completed',
  'Failed',
  'Cancelled',
] as const;
export type WorkflowStatus = (typeof WORKFLOW_STATUSES)[number];

export const PROVIDERS = ['Mock', 'OpenAI', 'Anthropic'] as const;
export type LlmProviderKind = (typeof PROVIDERS)[number];

export type MessageType = 'Thought' | 'Output' | 'Handoff' | 'Review' | 'HumanFeedback' | 'System' | 'Warning' | 'Error';
export type CircuitBreakerAction = 'AcceptLastOutput' | 'EscalateToHuman' | 'FailWorkflow';
export type HumanDecision = 'Approve' | 'Revise' | 'Abort';

export const TERMINAL_WORKFLOW_STATUSES: readonly WorkflowStatus[] = ['Completed', 'Failed', 'Cancelled'];
export const ACTIVE_STEP_STATUSES: readonly AgentStepStatus[] = ['Thinking', 'Reviewing'];

export interface TokenUsage {
  promptTokens: number;
  completionTokens: number;
  totalTokens: number;
  estimatedCostUsd: number;
}

export interface ExecutionPolicy {
  maxRevisions: number;
  requireApprovalForArchitecture: boolean;
  circuitBreakerAction: CircuitBreakerAction;
  maxHumanRevisions: number;
}

export interface AgentStep {
  id: string;
  sequence: number;
  kind: AgentStepKind;
  role: AgentRole;
  title: string;
  instruction: string;
  taskKey: string | null;
  parentStepId: string | null;
  iteration: number;
  dependsOn: string[];
  status: AgentStepStatus;
  requiresHumanApproval: boolean;
  revisionCount: number;
  maxRevisions: number;
  humanRevisionCount: number;
  circuitBreakerTripped: boolean;
  attemptCount: number;
  output: string | null;
  lastFeedback: string | null;
  errorMessage: string | null;
  usage: TokenUsage;
  totalLatencyMs: number;
  createdAtUtc: string;
  startedAtUtc: string | null;
  completedAtUtc: string | null;
}

export interface WorkflowDetail {
  id: string;
  title: string;
  goal: string;
  status: WorkflowStatus;
  provider: LlmProviderKind;
  model: string;
  policy: ExecutionPolicy;
  steps: AgentStep[];
  pendingApprovalStepId: string | null;
  finalOutput: string | null;
  failureReason: string | null;
  totalUsage: TokenUsage;
  totalLatencyMs: number;
  lastMessageSequence: number;
  createdAtUtc: string;
  startedAtUtc: string | null;
  completedAtUtc: string | null;
  /** Subject id of the user who started the run; null for runs created before authentication. */
  createdBy: string | null;
}

export interface WorkflowSummary {
  id: string;
  title: string;
  status: WorkflowStatus;
  provider: LlmProviderKind;
  model: string;
  taskCount: number;
  completedTaskCount: number;
  totalUsage: TokenUsage;
  totalLatencyMs: number;
  createdAtUtc: string;
  completedAtUtc: string | null;
  createdBy: string | null;
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface AgentMessage {
  id: string;
  workflowRunId: string;
  sequence: number;
  stepId: string | null;
  from: AgentRole;
  to: AgentRole | null;
  type: MessageType;
  content: string;
  payloadJson: string | null;
  usage: TokenUsage;
  latencyMs: number | null;
  createdAtUtc: string;
}

export interface LlmProviderStatus {
  provider: LlmProviderKind;
  configured: boolean;
  defaultModel: string;
}

export interface CreateWorkflowRequest {
  goal: string;
  provider?: LlmProviderKind;
  model?: string;
  maxRevisions?: number;
  requireApprovalForArchitecture?: boolean;
}

export interface SubmitApprovalRequest {
  stepId: string;
  decision: HumanDecision;
  feedback?: string;
}

/** RFC 7807 body produced by the API's global exception handler. */
export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  instance?: string;
  traceId?: string;
  errors?: Record<string, string[]>;
}

// ---------------------------------------------------------------- SignalR events

interface WorkflowEventBase<TType extends string> {
  type: TType;
  workflowRunId: string;
  occurredAtUtc: string;
}

export interface WorkflowCreatedEvent extends WorkflowEventBase<'workflow.created'> {
  goal: string;
  provider: LlmProviderKind;
  model: string;
}

export interface WorkflowStatusChangedEvent extends WorkflowEventBase<'workflow.status_changed'> {
  from: WorkflowStatus;
  to: WorkflowStatus;
  reason: string | null;
}

export interface StepCreatedEvent extends WorkflowEventBase<'step.created'> {
  stepId: string;
  sequence: number;
  kind: AgentStepKind;
  role: AgentRole;
  title: string;
  taskKey: string | null;
  parentStepId: string | null;
  iteration: number;
  dependsOn: string[];
  requiresHumanApproval: boolean;
}

export interface StepStatusChangedEvent extends WorkflowEventBase<'step.status_changed'> {
  stepId: string;
  role: AgentRole;
  from: AgentStepStatus;
  to: AgentStepStatus;
  revisionCount: number;
}

export interface MessageRecordedEvent extends WorkflowEventBase<'message.recorded'> {
  message: AgentMessage;
}

export interface TokenUsageEvent extends WorkflowEventBase<'telemetry.token_usage'> {
  stepId: string;
  role: AgentRole;
  model: string;
  usage: TokenUsage;
  latencyMs: number;
  runTotal: TokenUsage;
}

export interface ApprovalRequestedEvent extends WorkflowEventBase<'approval.requested'> {
  stepId: string;
  role: AgentRole;
  title: string;
  output: string | null;
  circuitBreakerTripped: boolean;
}

export interface ApprovalResolvedEvent extends WorkflowEventBase<'approval.resolved'> {
  stepId: string;
  decision: HumanDecision;
  feedback: string | null;
}

export interface CircuitBreakerTrippedEvent extends WorkflowEventBase<'circuit_breaker.tripped'> {
  stepId: string;
  role: AgentRole;
  revisionCount: number;
  maxRevisions: number;
  action: CircuitBreakerAction;
}

export type WorkflowEvent =
  | WorkflowCreatedEvent
  | WorkflowStatusChangedEvent
  | StepCreatedEvent
  | StepStatusChangedEvent
  | MessageRecordedEvent
  | TokenUsageEvent
  | ApprovalRequestedEvent
  | ApprovalResolvedEvent
  | CircuitBreakerTrippedEvent;

export type WorkflowEventType = WorkflowEvent['type'];

/** Critic verdict stored as the JSON payload of a `Review` message (review_result schema). */
export interface ReviewResult {
  reasoning: string[];
  verdict: 'approved' | 'revision_requested';
  score: number;
  issues: { severity: 'low' | 'medium' | 'high' | 'critical'; description: string; suggestion?: string }[];
  feedback: string;
}

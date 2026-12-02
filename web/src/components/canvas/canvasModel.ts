import { MarkerType, type Edge, type Node } from '@xyflow/react';
import {
  ACTIVE_STEP_STATUSES,
  type AgentStep,
  type CircuitBreakerTrippedEvent,
  type ReviewResult,
  type WorkflowDetail,
} from '../../api/types';
import { ROLE_META } from '../../lib/agents';

export const NODE_WIDTH = 268;
export const NODE_HEIGHT = 168;
export const REVIEW_WIDTH = 232;
export const REVIEW_HEIGHT = 128;

const COLUMN_GAP = 150;
const LANE_GAP = 56;
const REVIEW_GAP = 40;

export interface AgentNodeData extends Record<string, unknown> {
  step: AgentStep;
  /** Own verdict for review nodes; latest verdict for task nodes. */
  review: ReviewResult | null;
  /** Number of Critic reviews a task went through. */
  reviewCount: number;
  trip: CircuitBreakerTrippedEvent | null;
  pendingApproval: boolean;
  compact: boolean;
}

export type AgentFlowNode = Node<AgentNodeData, 'agent'>;

export type FlowEdgeKind = 'handoff' | 'review' | 'revision';

export interface FlowEdgeData extends Record<string, unknown> {
  kind: FlowEdgeKind;
  /** Work is flowing along this edge right now (target is thinking/reviewing). */
  active: boolean;
  /** The hand-off already happened. */
  done: boolean;
  color: string;
  label: string | null;
}

export type AgentFlowEdge = Edge<FlowEdgeData, 'flow'>;

export interface CanvasModel {
  nodes: AgentFlowNode[];
  edges: AgentFlowEdge[];
}

interface Inputs {
  workflow: WorkflowDetail;
  reviews: Map<string, ReviewResult>;
  trips: Record<string, CircuitBreakerTrippedEvent>;
}

const isActive = (step: AgentStep): boolean => ACTIVE_STEP_STATUSES.includes(step.status);
const IDLE_EDGE = '#334155';
const DONE_EDGE = '#64748b';
const REVISION_EDGE = '#f59e0b';

/** Column index of each task: 1 + the deepest task it depends on (planning is column 0). */
function taskDepths(tasks: AgentStep[]): Map<string, number> {
  const byId = new Map(tasks.map((t) => [t.id, t]));
  const depths = new Map<string, number>();
  const visiting = new Set<string>();

  const depthOf = (task: AgentStep): number => {
    const known = depths.get(task.id);
    if (known !== undefined) {
      return known;
    }
    if (visiting.has(task.id)) {
      return 1;
    }
    visiting.add(task.id);
    let depth = 1;
    for (const dependencyId of task.dependsOn) {
      const dependency = byId.get(dependencyId);
      if (dependency) {
        depth = Math.max(depth, depthOf(dependency) + 1);
      }
    }
    visiting.delete(task.id);
    depths.set(task.id, depth);
    return depth;
  };

  tasks.forEach(depthOf);
  return depths;
}

function edgeState(source: AgentStep, target: AgentStep): Pick<FlowEdgeData, 'active' | 'done'> {
  const active = isActive(target) && source.status === 'Completed';
  const done = source.status === 'Completed' && target.status !== 'Idle' && target.status !== 'Skipped';
  return { active, done };
}

function makeEdge(
  id: string,
  source: AgentStep,
  target: AgentStep,
  kind: FlowEdgeKind,
  handles: { sourceHandle: string; targetHandle: string },
  label: string | null = null,
): AgentFlowEdge {
  const state = edgeState(source, target);
  const color =
    kind === 'revision' ? REVISION_EDGE : state.active ? ROLE_META[target.role].hex : state.done ? DONE_EDGE : IDLE_EDGE;

  return {
    id,
    type: 'flow',
    source: source.id,
    target: target.id,
    ...handles,
    zIndex: state.active ? 2 : 0,
    markerEnd: { type: MarkerType.ArrowClosed, color, width: 16, height: 16 },
    data: { kind, color, label, ...state },
  };
}

/**
 * Lays out the workflow as columns of a DAG: planning → task columns by dependency depth →
 * synthesis. Each task owns a vertical lane holding its Critic reviews (one per iteration), so
 * the revision loop reads top-to-bottom while hand-offs read left-to-right.
 */
export function buildCanvasModel({ workflow, reviews, trips }: Inputs): CanvasModel {
  const steps = workflow.steps;
  const byId = new Map(steps.map((s) => [s.id, s]));
  const planning = steps.filter((s) => s.kind === 'Planning');
  const tasks = steps.filter((s) => s.kind === 'Task');
  const synthesis = steps.filter((s) => s.kind === 'Synthesis');

  const reviewsByTask = new Map<string, AgentStep[]>();
  for (const step of steps) {
    if (step.kind === 'Review' && step.parentStepId && byId.has(step.parentStepId)) {
      const lane = reviewsByTask.get(step.parentStepId) ?? [];
      lane.push(step);
      reviewsByTask.set(step.parentStepId, lane);
    }
  }
  for (const lane of reviewsByTask.values()) {
    lane.sort((a, b) => a.iteration - b.iteration || a.sequence - b.sequence);
  }

  const depths = taskDepths(tasks);
  const maxDepth = Math.max(0, ...depths.values());
  const columns = new Map<number, AgentStep[]>();
  for (const task of tasks) {
    const depth = depths.get(task.id) ?? 1;
    const column = columns.get(depth) ?? [];
    column.push(task);
    columns.set(depth, column);
  }
  for (const column of columns.values()) {
    column.sort((a, b) => a.sequence - b.sequence);
  }

  const laneHeight = (task: AgentStep): number => {
    const count = reviewsByTask.get(task.id)?.length ?? 0;
    return NODE_HEIGHT + count * (REVIEW_HEIGHT + REVIEW_GAP);
  };
  const columnHeight = (column: AgentStep[]): number =>
    column.reduce((sum, task) => sum + laneHeight(task), 0) + Math.max(0, column.length - 1) * LANE_GAP;
  const stackHeight = (count: number): number => count * NODE_HEIGHT + Math.max(0, count - 1) * LANE_GAP;

  const canvasHeight = Math.max(
    stackHeight(Math.max(1, planning.length)),
    stackHeight(synthesis.length),
    ...[...columns.values()].map(columnHeight),
  );
  const columnX = (depth: number): number => depth * (NODE_WIDTH + COLUMN_GAP);

  const nodes: AgentFlowNode[] = [];
  const latestReview = (taskId: string): ReviewResult | null => {
    const lane = reviewsByTask.get(taskId);
    for (let i = (lane?.length ?? 0) - 1; i >= 0; i--) {
      const reviewStep = lane?.[i];
      const verdict = reviewStep ? reviews.get(reviewStep.id) : undefined;
      if (verdict) {
        return verdict;
      }
    }
    return null;
  };

  const pushNode = (step: AgentStep, x: number, y: number, compact: boolean): void => {
    nodes.push({
      id: step.id,
      type: 'agent',
      position: { x, y },
      width: compact ? REVIEW_WIDTH : NODE_WIDTH,
      height: compact ? REVIEW_HEIGHT : NODE_HEIGHT,
      draggable: false,
      data: {
        step,
        review: step.kind === 'Review' ? (reviews.get(step.id) ?? null) : latestReview(step.id),
        reviewCount: reviewsByTask.get(step.id)?.length ?? 0,
        trip: trips[step.id] ?? null,
        pendingApproval: workflow.pendingApprovalStepId === step.id,
        compact,
      },
    });
  };

  const placeStack = (stack: AgentStep[], x: number): void => {
    let y = (canvasHeight - stackHeight(stack.length)) / 2;
    for (const step of stack) {
      pushNode(step, x, y, false);
      y += NODE_HEIGHT + LANE_GAP;
    }
  };

  placeStack(planning, columnX(0));

  for (const [depth, column] of [...columns.entries()].sort((a, b) => a[0] - b[0])) {
    const x = columnX(depth);
    let y = (canvasHeight - columnHeight(column)) / 2;
    for (const task of column) {
      pushNode(task, x, y, false);
      let reviewY = y + NODE_HEIGHT + REVIEW_GAP;
      for (const review of reviewsByTask.get(task.id) ?? []) {
        pushNode(review, x + (NODE_WIDTH - REVIEW_WIDTH) / 2, reviewY, true);
        reviewY += REVIEW_HEIGHT + REVIEW_GAP;
      }
      y += laneHeight(task) + LANE_GAP;
    }
  }

  placeStack(synthesis, columnX(maxDepth + 1));

  const edges: AgentFlowEdge[] = [];
  const horizontal = { sourceHandle: 'out', targetHandle: 'in' };
  const vertical = { sourceHandle: 'down', targetHandle: 'up' };

  for (const step of [...tasks, ...synthesis]) {
    for (const dependencyId of step.dependsOn) {
      const source = byId.get(dependencyId);
      if (source && source.kind !== 'Review') {
        edges.push(makeEdge(`h:${source.id}->${step.id}`, source, step, 'handoff', horizontal));
      }
    }
  }

  for (const [taskId, lane] of reviewsByTask) {
    const task = byId.get(taskId);
    if (!task) {
      continue;
    }
    lane.forEach((review, index) => {
      if (index === 0) {
        edges.push(makeEdge(`r:${task.id}->${review.id}`, task, review, 'review', vertical, 'inceleme'));
        return;
      }
      const previous = lane[index - 1];
      if (previous) {
        const verdict = reviews.get(previous.id);
        const label = verdict ? `revizyon · ${verdict.score}/10` : 'revizyon';
        edges.push(makeEdge(`v:${previous.id}->${review.id}`, previous, review, 'revision', vertical, label));
      }
    });
  }

  return { nodes, edges };
}

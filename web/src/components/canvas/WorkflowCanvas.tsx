import { useEffect, useMemo, useRef } from 'react';
import {
  Background,
  BackgroundVariant,
  Controls,
  MiniMap,
  ReactFlow,
  ReactFlowProvider,
  useReactFlow,
  useStore,
  type EdgeTypes,
  type NodeTypes,
} from '@xyflow/react';
import type { AgentMessage, CircuitBreakerTrippedEvent, WorkflowDetail } from '../../api/types';
import { ROLE_META } from '../../lib/agents';
import { reviewsByStep } from '../../lib/review';
import { AgentNode } from './AgentNode';
import { buildCanvasModel, type AgentFlowNode } from './canvasModel';
import { FlowEdge } from './FlowEdge';

const nodeTypes: NodeTypes = { agent: AgentNode };
const edgeTypes: EdgeTypes = { flow: FlowEdge };

interface WorkflowCanvasProps {
  workflow: WorkflowDetail;
  messages: AgentMessage[];
  trips: Record<string, CircuitBreakerTrippedEvent>;
  selectedStepId: string | null;
  onSelectStep: (stepId: string | null) => void;
}

function CanvasInner({ workflow, messages, trips, selectedStepId, onSelectStep }: WorkflowCanvasProps) {
  const { fitView } = useReactFlow<AgentFlowNode>();
  const reviews = useMemo(() => reviewsByStep(messages), [messages]);
  const model = useMemo(() => buildCanvasModel({ workflow, reviews, trips }), [workflow, reviews, trips]);

  const nodes = useMemo(
    () => model.nodes.map((node) => (node.id === selectedStepId ? { ...node, selected: true } : node)),
    [model.nodes, selectedStepId],
  );

  // Re-frame the graph when its shape changes (new run, new steps) or the viewport is resized
  // (inspector opened/closed, window resized) — not on every status tick.
  const viewportSize = useStore((state) => `${Math.round(state.width)}x${Math.round(state.height)}`);
  const frameKey = `${workflow.id}:${model.nodes.length}:${viewportSize}`;
  const lastFrameKey = useRef<string | null>(null);
  useEffect(() => {
    if (lastFrameKey.current === frameKey) {
      return;
    }
    lastFrameKey.current = frameKey;
    const timer = setTimeout(() => {
      // Never shrink below a legible zoom; the minimap and panning cover larger graphs.
      void fitView({ padding: 0.18, duration: 400, minZoom: 0.4, maxZoom: 1.1 });
    }, 60);
    return () => {
      clearTimeout(timer);
    };
  }, [frameKey, fitView]);

  return (
    <ReactFlow<AgentFlowNode>
      nodes={nodes}
      edges={model.edges}
      nodeTypes={nodeTypes}
      edgeTypes={edgeTypes}
      onNodeClick={(_, node) => {
        onSelectStep(node.id);
      }}
      onPaneClick={() => {
        onSelectStep(null);
      }}
      nodesDraggable={false}
      nodesConnectable={false}
      edgesFocusable={false}
      elementsSelectable
      minZoom={0.2}
      maxZoom={1.75}
      colorMode="dark"
      fitView
    >
      <Background variant={BackgroundVariant.Dots} gap={22} size={1.2} color="#1f2937" />
      <MiniMap
        pannable
        zoomable
        className="!rounded-lg !border !border-surface-600 !bg-surface-900"
        maskColor="rgba(7, 9, 13, 0.7)"
        nodeColor={(node) => ROLE_META[(node as AgentFlowNode).data.step.role].hex}
        nodeStrokeWidth={0}
      />
      <Controls showInteractive={false} className="!rounded-lg !border !border-surface-600 !shadow-none" />
    </ReactFlow>
  );
}

/** Live node map of a workflow run: one node per agent step, edges for hand-offs and reviews. */
export function WorkflowCanvas(props: WorkflowCanvasProps) {
  return (
    <ReactFlowProvider>
      <CanvasInner {...props} />
    </ReactFlowProvider>
  );
}

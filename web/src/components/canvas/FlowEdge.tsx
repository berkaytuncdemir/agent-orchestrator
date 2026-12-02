import { memo } from 'react';
import { BaseEdge, EdgeLabelRenderer, getSmoothStepPath, type EdgeProps } from '@xyflow/react';
import type { AgentFlowEdge } from './canvasModel';

/**
 * Hand-off edge. Idle edges are faint, completed ones solid; while work is flowing to the target
 * the edge gets marching dashes plus a travelling particle in the target agent's colour.
 */
function FlowEdgeComponent({
  id,
  sourceX,
  sourceY,
  targetX,
  targetY,
  sourcePosition,
  targetPosition,
  markerEnd,
  data,
}: EdgeProps<AgentFlowEdge>) {
  const [path, labelX, labelY] = getSmoothStepPath({
    sourceX,
    sourceY,
    targetX,
    targetY,
    sourcePosition,
    targetPosition,
    borderRadius: 14,
    offset: 24,
  });

  const color = data?.color ?? '#334155';
  const active = data?.active ?? false;
  const done = data?.done ?? false;
  const revision = data?.kind === 'revision';

  return (
    <>
      <BaseEdge
        id={id}
        path={path}
        markerEnd={markerEnd}
        style={{
          stroke: color,
          strokeWidth: active ? 2.25 : done ? 1.6 : 1.25,
          strokeOpacity: active || done || revision ? 1 : 0.7,
          strokeDasharray: revision ? '6 5' : done || active ? undefined : '4 6',
        }}
      />
      {active && (
        <>
          <path d={path} fill="none" stroke={color} strokeWidth={2.5} className="edge-flow-dash" strokeOpacity={0.9} />
          <circle r={4} fill={color} className="edge-particle">
            <animateMotion dur="1.4s" repeatCount="indefinite" path={path} rotate="auto" />
          </circle>
        </>
      )}
      {data?.label && (
        <EdgeLabelRenderer>
          <div
            className={`nodrag nopan pointer-events-none absolute rounded px-1.5 py-0.5 font-mono text-[10px] ring-1 ring-inset ${
              revision ? 'bg-amber-950/90 text-amber-300 ring-amber-500/30' : 'bg-surface-900/95 text-slate-400 ring-white/10'
            }`}
            style={{ transform: `translate(-50%, -50%) translate(${labelX}px, ${labelY}px)` }}
          >
            {data.label}
          </div>
        </EdgeLabelRenderer>
      )}
    </>
  );
}

export const FlowEdge = memo(FlowEdgeComponent);

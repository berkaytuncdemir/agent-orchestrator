import { memo, type CSSProperties } from 'react';
import { Handle, Position, type NodeProps } from '@xyflow/react';
import { Clock, Coins, Hand, RotateCcw, ShieldCheck, Zap } from 'lucide-react';
import { ACTIVE_STEP_STATUSES } from '../../api/types';
import { KIND_LABEL, ROLE_META, STEP_STATUS_META } from '../../lib/agents';
import { formatCost, formatLatency, formatTokens } from '../../lib/format';
import { ACCEPT_SCORE, MAX_SCORE } from '../../lib/review';
import type { AgentFlowNode } from './canvasModel';

const handleClass = '!h-2 !w-2 !min-w-0 !border-0 !bg-slate-600';

function ScoreChip({ score }: { score: number }) {
  const accepted = score >= ACCEPT_SCORE;
  return (
    <span
      className={`inline-flex items-center gap-1 rounded px-1.5 py-0.5 font-mono text-[10px] font-semibold ring-1 ring-inset ${
        accepted ? 'bg-emerald-500/10 text-emerald-300 ring-emerald-400/30' : 'bg-amber-500/10 text-amber-300 ring-amber-400/30'
      }`}
      title={`Critic skoru (kabul eşiği ${ACCEPT_SCORE}/${MAX_SCORE})`}
    >
      {score}/{MAX_SCORE}
    </span>
  );
}

function AgentNodeComponent({ data, selected }: NodeProps<AgentFlowNode>) {
  const { step, review, reviewCount, pendingApproval, compact } = data;
  const role = ROLE_META[step.role];
  const status = STEP_STATUS_META[step.status];
  const RoleIcon = role.icon;
  const StatusIcon = status.icon;
  const active = ACTIVE_STEP_STATUSES.includes(step.status);
  const awaiting = step.status === 'AwaitingApproval';
  const dimmed = step.status === 'Skipped';

  const glowColor = awaiting ? '#fb923c' : role.hex;
  const style = {
    '--glow': `${glowColor}aa`,
    '--glow-soft': `${glowColor}40`,
  } as CSSProperties;

  const border = selected
    ? 'border-sky-400/80'
    : awaiting
      ? 'border-orange-400/70'
      : step.status === 'Failed'
        ? 'border-rose-500/60'
        : active
          ? 'border-transparent'
          : 'border-surface-600';

  return (
    <div
      style={style}
      className={`group relative flex h-full w-full flex-col overflow-hidden rounded-xl border bg-surface-850/95 shadow-lg shadow-black/40 backdrop-blur transition-colors ${border} ${
        active || awaiting ? 'animate-node-glow' : ''
      } ${dimmed ? 'opacity-45' : ''} hover:border-slate-500`}
    >
      <Handle type="target" position={Position.Left} id="in" className={handleClass} isConnectable={false} />
      <Handle type="target" position={Position.Top} id="up" className={handleClass} isConnectable={false} />
      <Handle type="source" position={Position.Right} id="out" className={handleClass} isConnectable={false} />
      <Handle type="source" position={Position.Bottom} id="down" className={handleClass} isConnectable={false} />

      {active && (
        <div
          className="pointer-events-none absolute inset-x-0 top-0 h-0.5 animate-pulse"
          style={{ background: `linear-gradient(90deg, transparent, ${role.hex}, transparent)` }}
        />
      )}

      <div className="flex items-center gap-2 px-3 pt-2.5">
        <span className={`flex h-7 w-7 shrink-0 items-center justify-center rounded-lg ring-1 ring-inset ${role.chip}`}>
          <RoleIcon className="h-4 w-4" aria-hidden />
        </span>
        <div className="min-w-0 flex-1 leading-tight">
          <div className={`truncate text-[11px] font-semibold uppercase tracking-wider ${role.text}`}>{role.label}</div>
          <div className="truncate font-mono text-[10px] text-slate-500">
            {KIND_LABEL[step.kind]}
            {step.taskKey ? ` · ${step.taskKey}` : ''}
            {step.kind === 'Review' ? ` · iter ${step.iteration}` : ''}
          </div>
        </div>
        {review && <ScoreChip score={review.score} />}
      </div>

      <div
        className={`px-3 pt-1.5 font-medium leading-snug text-slate-100 ${compact ? 'line-clamp-1 text-[12px]' : 'line-clamp-2 text-[13px]'}`}
        title={step.title}
      >
        {step.title}
      </div>

      <div className="mt-auto flex flex-col gap-1.5 px-3 pb-2.5">
        <div className="flex items-center gap-1.5">
          <span
            className={`inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[10px] font-semibold ring-1 ring-inset ${status.pill}`}
          >
            <StatusIcon className={`h-3 w-3 ${status.spin ? 'animate-spin' : ''}`} aria-hidden />
            {status.label}
          </span>
          {!compact && step.kind === 'Task' && (step.revisionCount > 0 || reviewCount > 0) && (
            <span
              className="inline-flex items-center gap-0.5 font-mono text-[10px] text-slate-400"
              title="Critic revizyonları / devre kesici sınırı"
            >
              <RotateCcw className="h-3 w-3" aria-hidden />
              {step.revisionCount}/{step.maxRevisions}
            </span>
          )}
          <span className="ml-auto flex items-center gap-1">
            {step.circuitBreakerTripped && (
              <span title="Devre kesici tetiklendi" className="text-amber-400">
                <Zap className="h-3.5 w-3.5" aria-label="Devre kesici tetiklendi" />
              </span>
            )}
            {step.requiresHumanApproval && !pendingApproval && (
              <span title="İnsan onayı gerektirir" className="text-slate-500">
                <ShieldCheck className="h-3.5 w-3.5" aria-label="İnsan onayı gerektirir" />
              </span>
            )}
            {pendingApproval && (
              <span title="Onayınızı bekliyor" className="text-orange-300">
                <Hand className="h-3.5 w-3.5 animate-bounce" aria-label="Onayınızı bekliyor" />
              </span>
            )}
          </span>
        </div>

        <div className="grid grid-cols-3 gap-1 rounded-md bg-surface-950/60 px-2 py-1 font-mono text-[10px] text-slate-400 ring-1 ring-inset ring-white/5">
          <span className="truncate" title={`${step.usage.promptTokens} prompt + ${step.usage.completionTokens} completion`}>
            <span className="text-slate-600">tok </span>
            {formatTokens(step.usage.totalTokens)}
          </span>
          <span className="flex items-center gap-0.5 truncate" title="Tahmini maliyet">
            <Coins className="h-3 w-3 shrink-0 text-slate-600" aria-hidden />
            {formatCost(step.usage.estimatedCostUsd)}
          </span>
          <span className="flex items-center gap-0.5 truncate" title="Toplam LLM gecikmesi">
            <Clock className="h-3 w-3 shrink-0 text-slate-600" aria-hidden />
            {formatLatency(step.totalLatencyMs)}
          </span>
        </div>
      </div>
    </div>
  );
}

export const AgentNode = memo(AgentNodeComponent);

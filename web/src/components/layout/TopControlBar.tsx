import { useState, type FormEvent, type ReactNode } from 'react';
import { Clock, Coins, Cpu, Loader2, Menu, Play, Square, Workflow } from 'lucide-react';
import {
  PROVIDERS,
  TERMINAL_WORKFLOW_STATUSES,
  type LlmProviderKind,
  type LlmProviderStatus,
  type WorkflowDetail,
} from '../../api/types';
import { WORKFLOW_STATUS_META } from '../../lib/agents';
import { formatCost, formatLatency, formatTokens } from '../../lib/format';
import type { HubStatus } from '../../hooks/useWorkflowHub';
import { ConnectionIndicator } from '../common/ConnectionIndicator';

export const MIN_GOAL_LENGTH = 10;
export const MAX_GOAL_LENGTH = 4000;

interface TopControlBarProps {
  providers: LlmProviderStatus[];
  workflow: WorkflowDetail | null;
  hubStatus: HubStatus;
  syncing: boolean;
  lastSyncedAt: number | null;
  historyOpen: boolean;
  onToggleHistory: () => void;
  /** Re-opens the approval dialog; present only while a checkpoint is pending. */
  onShowApproval?: () => void;
  onResync: () => void;
  onStart: (goal: string, provider: LlmProviderKind) => Promise<boolean>;
  onCancel: () => Promise<void>;
  /** False while nobody is signed in: starting a workflow needs an authenticated operator. */
  canStart: boolean;
  /** Why the signed-in user may not cancel the shown workflow; null when they may. */
  steerLock: string | null;
  /** Rendered at the end of the bar (the session indicator). */
  sessionSlot?: ReactNode;
}

export function TopControlBar({
  providers,
  workflow,
  hubStatus,
  syncing,
  lastSyncedAt,
  historyOpen,
  onToggleHistory,
  onShowApproval,
  onResync,
  onStart,
  onCancel,
  canStart,
  steerLock,
  sessionSlot,
}: TopControlBarProps) {
  const [goal, setGoal] = useState('');
  const [provider, setProvider] = useState<LlmProviderKind>('Mock');
  const [starting, setStarting] = useState(false);
  const [cancelling, setCancelling] = useState(false);

  const trimmed = goal.trim();
  const goalValid = trimmed.length >= MIN_GOAL_LENGTH && trimmed.length <= MAX_GOAL_LENGTH;
  const providerStatus = providers.find((p) => p.provider === provider);
  const fallsBackToMock = provider !== 'Mock' && providerStatus !== undefined && !providerStatus.configured;
  const running = workflow !== null && !TERMINAL_WORKFLOW_STATUSES.includes(workflow.status);
  const status = workflow ? WORKFLOW_STATUS_META[workflow.status] : null;
  const StatusIcon = status?.icon;

  const submit = async (event: FormEvent): Promise<void> => {
    event.preventDefault();
    if (!goalValid || starting) {
      return;
    }
    setStarting(true);
    try {
      if (await onStart(trimmed, provider)) {
        setGoal('');
      }
    } finally {
      setStarting(false);
    }
  };

  const cancel = async (): Promise<void> => {
    setCancelling(true);
    try {
      await onCancel();
    } finally {
      setCancelling(false);
    }
  };

  return (
    <header className="z-30 flex flex-wrap items-center gap-x-4 gap-y-2 border-b border-surface-700 bg-surface-900/95 px-4 py-2.5 backdrop-blur">
      <div className="flex items-center gap-2.5">
        <button
          type="button"
          onClick={onToggleHistory}
          className={`rounded-lg p-1.5 hover:bg-surface-700 hover:text-slate-200 ${historyOpen ? 'text-slate-200' : 'text-slate-500'}`}
          aria-label="Geçmiş çalıştırmalar"
          title="Geçmiş çalıştırmalar"
          aria-pressed={historyOpen}
        >
          <Menu className="h-5 w-5" />
        </button>
        <div className="flex items-center gap-2">
          <span className="flex h-8 w-8 items-center justify-center rounded-lg bg-gradient-to-br from-sky-500/30 to-violet-500/30 ring-1 ring-inset ring-white/10">
            <Workflow className="h-[18px] w-[18px] text-sky-200" aria-hidden />
          </span>
          <div className="hidden leading-tight sm:block">
            <div className="text-sm font-semibold text-slate-100">Agent Orchestrator</div>
            <div className="font-mono text-[10px] text-slate-500">multi-agent workflow engine</div>
          </div>
        </div>
        <ConnectionIndicator status={hubStatus} syncing={syncing} lastSyncedAt={lastSyncedAt} onResync={onResync} />
      </div>

      <form onSubmit={(e) => void submit(e)} className="flex min-w-[320px] flex-1 items-center gap-2">
        <div className="relative flex-1">
          <input
            value={goal}
            onChange={(e) => {
              setGoal(e.target.value);
            }}
            maxLength={MAX_GOAL_LENGTH}
            placeholder="Ajanlara bir hedef ver… örn. E-ticaret için veritabanı şemasını tasarla ve güvenlik risklerini analiz et"
            aria-label="İş akışı hedefi"
            className="h-9 w-full rounded-lg border border-surface-600 bg-surface-950 px-3 pr-14 text-sm text-slate-100 placeholder:text-slate-600 focus:border-sky-500/60 focus:outline-none focus:ring-2 focus:ring-sky-500/20"
          />
          <span
            className={`pointer-events-none absolute right-3 top-1/2 -translate-y-1/2 font-mono text-[10px] ${
              trimmed.length > 0 && !goalValid ? 'text-amber-400' : 'text-slate-600'
            }`}
          >
            {trimmed.length}
          </span>
        </div>

        <div
          className="flex h-9 items-center rounded-lg border border-surface-600 bg-surface-950 p-0.5"
          role="radiogroup"
          aria-label="LLM sağlayıcısı"
        >
          {PROVIDERS.map((kind) => {
            const info = providers.find((p) => p.provider === kind);
            const selected = kind === provider;
            const configured = kind === 'Mock' || (info?.configured ?? false);
            return (
              <button
                type="button"
                role="radio"
                aria-checked={selected}
                key={kind}
                onClick={() => {
                  setProvider(kind);
                }}
                title={info ? `${kind} · ${info.defaultModel}${configured ? '' : ' · API anahtarı yok'}` : kind}
                className={`flex h-full items-center gap-1.5 rounded-md px-2.5 text-xs font-medium transition-colors ${
                  selected ? 'bg-surface-700 text-slate-100' : 'text-slate-500 hover:text-slate-300'
                }`}
              >
                <span className={`h-1.5 w-1.5 rounded-full ${configured ? 'bg-emerald-400' : 'bg-slate-600'}`} aria-hidden />
                {kind}
              </button>
            );
          })}
        </div>

        <button
          type="submit"
          disabled={!goalValid || starting || !canStart}
          title={
            !canStart
              ? 'İş akışı başlatmak için oturum açın'
              : goalValid
                ? fallsBackToMock
                  ? `${provider} için API anahtarı yok; iş akışı Mock sağlayıcıyla çalışacak`
                  : 'İş akışını başlat'
                : `Hedef ${MIN_GOAL_LENGTH}-${MAX_GOAL_LENGTH} karakter olmalı`
          }
          className="inline-flex h-9 items-center gap-1.5 rounded-lg bg-sky-500 px-3.5 text-sm font-semibold text-sky-950 shadow-lg shadow-sky-500/20 hover:bg-sky-400 disabled:cursor-not-allowed disabled:bg-surface-700 disabled:text-slate-500 disabled:shadow-none"
        >
          {starting ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : <Play className="h-4 w-4" aria-hidden />}
          Başlat
        </button>
      </form>

      {workflow && status && StatusIcon && (
        <div className="flex items-center gap-3">
          {onShowApproval ? (
            <button
              type="button"
              onClick={onShowApproval}
              title="Onay penceresini aç"
              className={`inline-flex animate-pulse items-center gap-1.5 rounded-full px-2.5 py-1 text-xs font-semibold ring-1 ring-inset hover:animate-none ${status.pill}`}
            >
              <StatusIcon className="h-3.5 w-3.5" aria-hidden />
              {status.label}
            </button>
          ) : (
            <span
              className={`inline-flex items-center gap-1.5 rounded-full px-2.5 py-1 text-xs font-semibold ring-1 ring-inset ${status.pill}`}
            >
              <StatusIcon className={`h-3.5 w-3.5 ${status.spin ? 'animate-spin' : ''}`} aria-hidden />
              {status.label}
            </span>
          )}
          <div className="hidden items-center gap-3 font-mono text-xs text-slate-400 lg:flex">
            <span className="flex items-center gap-1" title={`${workflow.provider} · ${workflow.model}`}>
              <Cpu className="h-3.5 w-3.5 text-slate-600" aria-hidden />
              {workflow.provider}
            </span>
            <span title="Toplam token">{formatTokens(workflow.totalUsage.totalTokens)} tok</span>
            <span className="flex items-center gap-1" title="Tahmini maliyet">
              <Coins className="h-3.5 w-3.5 text-slate-600" aria-hidden />
              {formatCost(workflow.totalUsage.estimatedCostUsd)}
            </span>
            <span className="flex items-center gap-1" title="Toplam LLM gecikmesi">
              <Clock className="h-3.5 w-3.5 text-slate-600" aria-hidden />
              {formatLatency(workflow.totalLatencyMs)}
            </span>
          </div>
          <button
            type="button"
            onClick={() => void cancel()}
            disabled={!running || cancelling || steerLock !== null}
            title={steerLock ?? 'İş akışını iptal et'}
            className="inline-flex h-8 items-center gap-1.5 rounded-lg px-3 text-xs font-semibold text-rose-300 ring-1 ring-inset ring-rose-500/40 hover:bg-rose-500/10 disabled:cursor-not-allowed disabled:text-slate-600 disabled:ring-surface-600 disabled:hover:bg-transparent"
          >
            {cancelling ? (
              <Loader2 className="h-3.5 w-3.5 animate-spin" aria-hidden />
            ) : (
              <Square className="h-3.5 w-3.5" aria-hidden />
            )}
            İptal
          </button>
        </div>
      )}

      {sessionSlot && <div className="ml-auto flex items-center">{sessionSlot}</div>}
    </header>
  );
}

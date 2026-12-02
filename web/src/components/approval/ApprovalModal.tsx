import { useEffect, useMemo } from 'react';
import { ShieldAlert, X, Zap } from 'lucide-react';
import type { AgentMessage, AgentStep } from '../../api/types';
import { ROLE_META } from '../../lib/agents';
import { formatCost, formatLatency, formatTokens } from '../../lib/format';
import { ACCEPT_SCORE, MAX_SCORE, parseReview } from '../../lib/review';
import { Markdown } from '../common/Markdown';
import { DecisionControls, type DecisionHandler } from './DecisionControls';

interface ApprovalModalProps {
  step: AgentStep;
  steps: AgentStep[];
  messages: AgentMessage[];
  onDecision: DecisionHandler;
  /** Explains why the signed-in user cannot decide; null when they can. */
  decisionLock?: string | null;
  /** Hides the dialog without deciding; the run keeps waiting. */
  onDefer: () => void;
  onInspect: (stepId: string) => void;
}

/**
 * Human-in-the-loop checkpoint. The run is paused on the server until a decision arrives, so the
 * dialog shows exactly what is being approved: the agent's latest output and the Critic's verdict.
 */
export function ApprovalModal({
  step,
  steps,
  messages,
  onDecision,
  decisionLock = null,
  onDefer,
  onInspect,
}: ApprovalModalProps) {
  const role = ROLE_META[step.role];
  const RoleIcon = role.icon;

  useEffect(() => {
    const onKey = (e: KeyboardEvent): void => {
      if (e.key === 'Escape') {
        onDefer();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('keydown', onKey);
    };
  }, [onDefer]);

  const verdict = useMemo(() => {
    const reviewIds = new Set(steps.filter((s) => s.kind === 'Review' && s.parentStepId === step.id).map((s) => s.id));
    for (let i = messages.length - 1; i >= 0; i--) {
      const message = messages[i];
      if (message?.stepId && reviewIds.has(message.stepId)) {
        const review = parseReview(message);
        if (review) {
          return review;
        }
      }
    }
    return null;
  }, [messages, steps, step.id]);

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/60 p-4 backdrop-blur-sm">
      <div
        role="dialog"
        aria-modal="true"
        aria-labelledby="approval-title"
        className="flex max-h-[88vh] w-full max-w-3xl animate-fade-in flex-col overflow-hidden rounded-2xl border border-orange-400/40 bg-surface-850 shadow-2xl shadow-black/70"
      >
        <header className="flex items-start gap-3 border-b border-surface-700 px-6 py-4">
          <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-xl bg-orange-500/15 text-orange-300 ring-1 ring-inset ring-orange-400/40">
            <ShieldAlert className="h-5 w-5" aria-hidden />
          </span>
          <div className="min-w-0 flex-1">
            <div className="text-[11px] font-semibold uppercase tracking-wider text-orange-300">İnsan onayı gerekiyor</div>
            <h2 id="approval-title" className="mt-0.5 text-base font-semibold text-slate-50">
              {step.title}
            </h2>
            <div className="mt-1.5 flex flex-wrap items-center gap-x-3 gap-y-1 text-xs text-slate-400">
              <span className={`inline-flex items-center gap-1 ${role.text}`}>
                <RoleIcon className="h-3.5 w-3.5" aria-hidden />
                {role.label}
                {step.taskKey ? ` · ${step.taskKey}` : ''}
              </span>
              <span className="font-mono">
                {formatTokens(step.usage.totalTokens)} tok · {formatCost(step.usage.estimatedCostUsd)} ·{' '}
                {formatLatency(step.totalLatencyMs)}
              </span>
              <span className="font-mono">
                revizyon {step.revisionCount}/{step.maxRevisions}
              </span>
              {step.circuitBreakerTripped && (
                <span className="inline-flex items-center gap-1 text-amber-300">
                  <Zap className="h-3.5 w-3.5" aria-hidden />
                  devre kesici: insana yönlendirildi
                </span>
              )}
            </div>
          </div>
          <button
            type="button"
            onClick={onDefer}
            aria-label="Sonra karar ver"
            title="Sonra karar ver (akış beklemeye devam eder)"
            className="rounded-lg p-1.5 text-slate-500 hover:bg-surface-700 hover:text-slate-200"
          >
            <X className="h-5 w-5" />
          </button>
        </header>

        <div className="min-h-0 flex-1 overflow-y-auto px-6 py-4">
          {verdict && (
            <div className="mb-4 flex items-start gap-3 rounded-lg bg-surface-900 p-3 ring-1 ring-inset ring-white/5">
              <div
                className={`font-mono text-2xl font-semibold ${verdict.score >= ACCEPT_SCORE ? 'text-emerald-300' : 'text-amber-300'}`}
              >
                {verdict.score}
                <span className="text-sm text-slate-500">/{MAX_SCORE}</span>
              </div>
              <div className="text-sm">
                <div className="text-[11px] font-semibold uppercase tracking-wider text-slate-500">
                  Son Critic değerlendirmesi
                </div>
                <p className="mt-0.5 text-slate-300">{verdict.feedback}</p>
              </div>
            </div>
          )}
          {step.output ? (
            <Markdown>{step.output}</Markdown>
          ) : (
            <p className="text-sm italic text-slate-500">Bu adım için çıktı yok.</p>
          )}
        </div>

        <footer className="border-t border-surface-700 bg-surface-900/60 px-6 py-4">
          <DecisionControls stepId={step.id} onDecision={onDecision} lockedReason={decisionLock} autoFocus />
          <div className="mt-3 flex items-center justify-between text-[11px] text-slate-500">
            <span>Esc: sonra karar ver. Akış siz karar verene kadar bekler.</span>
            <button
              type="button"
              onClick={() => {
                onInspect(step.id);
              }}
              className="text-sky-300 hover:text-sky-200"
            >
              Inspector'da aç
            </button>
          </div>
        </footer>
      </div>
    </div>
  );
}

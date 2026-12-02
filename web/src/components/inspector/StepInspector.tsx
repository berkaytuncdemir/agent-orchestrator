import { useEffect, useMemo, type ReactNode } from 'react';
import { AlertTriangle, ChevronRight, ClipboardCheck, MessageSquareText, ShieldAlert, X, Zap } from 'lucide-react';
import type { AgentMessage, AgentStep, CircuitBreakerTrippedEvent, ReviewResult, WorkflowDetail } from '../../api/types';
import { KIND_LABEL, ROLE_META, STEP_STATUS_META } from '../../lib/agents';
import { formatCost, formatLatency, formatTime, formatTokens } from '../../lib/format';
import { ACCEPT_SCORE, MAX_SCORE, parseReview } from '../../lib/review';
import { DecisionControls, type DecisionHandler } from '../approval/DecisionControls';
import { Markdown } from '../common/Markdown';

interface StepInspectorProps {
  workflow: WorkflowDetail;
  step: AgentStep;
  messages: AgentMessage[];
  trip: CircuitBreakerTrippedEvent | null;
  onClose: () => void;
  onSelectStep: (stepId: string) => void;
  onDecision: DecisionHandler;
  /** Explains why the signed-in user cannot decide; null when they can. */
  decisionLock?: string | null;
}

const SEVERITY_CLASS: Record<ReviewResult['issues'][number]['severity'], string> = {
  low: 'bg-slate-500/15 text-slate-300 ring-slate-400/30',
  medium: 'bg-sky-500/15 text-sky-300 ring-sky-400/30',
  high: 'bg-amber-500/15 text-amber-300 ring-amber-400/30',
  critical: 'bg-rose-500/15 text-rose-300 ring-rose-400/30',
};

const ACTION_LABEL: Record<CircuitBreakerTrippedEvent['action'], string> = {
  AcceptLastOutput: 'son çıktı kabul edildi',
  EscalateToHuman: 'insana yönlendirildi',
  FailWorkflow: 'iş akışı durduruldu',
};

function Section({ title, icon, children }: { title: string; icon?: ReactNode; children: ReactNode }) {
  return (
    <section className="border-t border-surface-700 px-5 py-4">
      <h3 className="mb-2.5 flex items-center gap-1.5 text-[11px] font-semibold uppercase tracking-wider text-slate-500">
        {icon}
        {title}
      </h3>
      {children}
    </section>
  );
}

function Metric({ label, value, hint }: { label: string; value: string; hint?: string }) {
  return (
    <div className="rounded-lg bg-surface-900 px-3 py-2 ring-1 ring-inset ring-white/5" title={hint}>
      <div className="text-[10px] uppercase tracking-wider text-slate-500">{label}</div>
      <div className="mt-0.5 font-mono text-sm text-slate-100">{value}</div>
    </div>
  );
}

function ReviewCard({ review }: { review: ReviewResult }) {
  const accepted = review.verdict === 'approved' && review.score >= ACCEPT_SCORE;
  const percent = Math.min(100, Math.max(0, (review.score / MAX_SCORE) * 100));
  return (
    <div className="space-y-3">
      <div className="flex items-center gap-3">
        <div className={`font-mono text-3xl font-semibold ${accepted ? 'text-emerald-300' : 'text-amber-300'}`}>
          {review.score}
          <span className="text-base text-slate-500">/{MAX_SCORE}</span>
        </div>
        <div className="flex-1">
          <div className="relative h-2 overflow-hidden rounded-full bg-surface-700">
            <div
              className={`h-full rounded-full ${accepted ? 'bg-emerald-400' : 'bg-amber-400'}`}
              style={{ width: `${percent}%` }}
            />
            <div
              className="absolute inset-y-0 w-px bg-slate-300/70"
              style={{ left: `${(ACCEPT_SCORE / MAX_SCORE) * 100}%` }}
              title={`Kabul eşiği ${ACCEPT_SCORE}`}
            />
          </div>
          <div className="mt-1 text-xs text-slate-400">
            {accepted ? 'Onaylandı' : 'Revizyon istendi'} · kabul eşiği {ACCEPT_SCORE}
          </div>
        </div>
      </div>
      <p className="text-sm text-slate-300">{review.feedback}</p>
      {review.issues.length > 0 && (
        <ul className="space-y-2">
          {review.issues.map((issue, index) => (
            <li key={`${issue.severity}-${index}`} className="rounded-lg bg-surface-900 p-2.5 ring-1 ring-inset ring-white/5">
              <div className="flex items-start gap-2">
                <span
                  className={`mt-0.5 shrink-0 rounded px-1.5 py-0.5 font-mono text-[10px] uppercase ring-1 ring-inset ${SEVERITY_CLASS[issue.severity]}`}
                >
                  {issue.severity}
                </span>
                <div className="text-sm text-slate-200">
                  {issue.description}
                  {issue.suggestion && <div className="mt-1 text-xs text-slate-400">→ {issue.suggestion}</div>}
                </div>
              </div>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

/** Right-hand drawer with everything known about one agent step. */
export function StepInspector({
  workflow,
  step,
  messages,
  trip,
  onClose,
  onSelectStep,
  onDecision,
  decisionLock = null,
}: StepInspectorProps) {
  const role = ROLE_META[step.role];
  const status = STEP_STATUS_META[step.status];
  const RoleIcon = role.icon;
  const StatusIcon = status.icon;

  useEffect(() => {
    const onKey = (e: KeyboardEvent): void => {
      if (e.key === 'Escape') {
        onClose();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('keydown', onKey);
    };
  }, [onClose]);

  const stepMessages = useMemo(() => messages.filter((m) => m.stepId === step.id), [messages, step.id]);
  const thoughts = useMemo(() => stepMessages.filter((m) => m.type === 'Thought'), [stepMessages]);
  const ownReview = useMemo(() => {
    for (let i = stepMessages.length - 1; i >= 0; i--) {
      const message = stepMessages[i];
      const review = message ? parseReview(message) : null;
      if (review) {
        return review;
      }
    }
    return null;
  }, [stepMessages]);

  const reviewSteps = useMemo(
    () =>
      workflow.steps.filter((s) => s.kind === 'Review' && s.parentStepId === step.id).sort((a, b) => a.iteration - b.iteration),
    [workflow.steps, step.id],
  );
  const reviewScores = useMemo(() => {
    const scores = new Map<string, number>();
    for (const message of messages) {
      const review = message.stepId ? parseReview(message) : null;
      if (review && message.stepId) {
        scores.set(message.stepId, review.score);
      }
    }
    return scores;
  }, [messages]);

  const parent = step.parentStepId ? workflow.steps.find((s) => s.id === step.parentStepId) : undefined;
  const latestTaskReview = reviewSteps.length > 0 ? reviewSteps[reviewSteps.length - 1] : undefined;
  const latestTaskVerdict = useMemo(() => {
    if (!latestTaskReview) {
      return null;
    }
    for (let i = messages.length - 1; i >= 0; i--) {
      const message = messages[i];
      if (message?.stepId === latestTaskReview.id) {
        const review = parseReview(message);
        if (review) {
          return review;
        }
      }
    }
    return null;
  }, [latestTaskReview, messages]);
  const review = step.kind === 'Review' ? ownReview : latestTaskVerdict;
  const isPending = workflow.pendingApprovalStepId === step.id && step.status === 'AwaitingApproval';
  const output = step.kind === 'Synthesis' ? (workflow.finalOutput ?? step.output) : step.output;

  return (
    <aside
      className="flex h-full w-[460px] shrink-0 animate-slide-in flex-col border-l border-surface-600 bg-surface-850 shadow-2xl shadow-black/60 max-lg:absolute max-lg:inset-y-0 max-lg:right-0 max-lg:z-20 max-lg:w-full max-lg:max-w-[520px]"
      aria-label="Adım detayları"
    >
      <header className="flex items-start gap-3 px-5 pb-4 pt-5">
        <span className={`flex h-10 w-10 shrink-0 items-center justify-center rounded-xl ring-1 ring-inset ${role.chip}`}>
          <RoleIcon className="h-5 w-5" aria-hidden />
        </span>
        <div className="min-w-0 flex-1">
          <div className={`text-[11px] font-semibold uppercase tracking-wider ${role.text}`}>
            {role.label} · {KIND_LABEL[step.kind]}
            {step.taskKey ? ` · ${step.taskKey}` : ''}
          </div>
          <h2 className="mt-0.5 text-base font-semibold leading-snug text-slate-50">{step.title}</h2>
          <div className="mt-2 flex flex-wrap items-center gap-2">
            <span
              className={`inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-[11px] font-semibold ring-1 ring-inset ${status.pill}`}
            >
              <StatusIcon className={`h-3 w-3 ${status.spin ? 'animate-spin' : ''}`} aria-hidden />
              {status.label}
            </span>
            {step.kind === 'Review' && <span className="font-mono text-[11px] text-slate-500">iterasyon {step.iteration}</span>}
            <span className="font-mono text-[11px] text-slate-500">
              {formatTime(step.startedAtUtc)} → {formatTime(step.completedAtUtc)}
            </span>
          </div>
        </div>
        <button
          type="button"
          onClick={onClose}
          className="rounded-lg p-1.5 text-slate-500 hover:bg-surface-700 hover:text-slate-200"
          aria-label="Kapat"
        >
          <X className="h-5 w-5" />
        </button>
      </header>

      <div className="flex-1 overflow-y-auto">
        {isPending && (
          <div className="px-5 pb-4">
            <div className="space-y-3 rounded-xl border border-orange-400/40 bg-orange-500/5 p-4">
              <div className="flex items-center gap-2 text-sm font-medium text-orange-200">
                <ShieldAlert className="h-4 w-4" aria-hidden />
                Bu adım insan onayı bekliyor
              </div>
              <DecisionControls key={step.id} stepId={step.id} onDecision={onDecision} lockedReason={decisionLock} />
            </div>
          </div>
        )}

        <div className="grid grid-cols-3 gap-2 px-5 pb-4">
          <Metric
            label="Token"
            value={formatTokens(step.usage.totalTokens)}
            hint={`${step.usage.promptTokens} prompt + ${step.usage.completionTokens} completion`}
          />
          <Metric label="Maliyet" value={formatCost(step.usage.estimatedCostUsd)} />
          <Metric label="Gecikme" value={formatLatency(step.totalLatencyMs)} hint="Bu adımdaki LLM çağrılarının toplam süresi" />
          {step.kind === 'Task' && (
            <>
              <Metric
                label="Revizyon"
                value={`${step.revisionCount}/${step.maxRevisions}`}
                hint="Critic revizyonları / devre kesici sınırı"
              />
              <Metric label="Deneme" value={String(step.attemptCount)} />
              <Metric label="İnsan revizyonu" value={String(step.humanRevisionCount)} />
            </>
          )}
        </div>

        {(step.circuitBreakerTripped || trip) && (
          <div className="mx-5 mb-4 flex items-start gap-2 rounded-lg border border-amber-500/40 bg-amber-500/10 p-3 text-sm text-amber-200">
            <Zap className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />
            <div>
              Devre kesici tetiklendi
              {trip ? `: ${trip.revisionCount}/${trip.maxRevisions} revizyon sonrası ${ACTION_LABEL[trip.action]}.` : '.'}
            </div>
          </div>
        )}

        {step.errorMessage && (
          <div className="mx-5 mb-4 flex items-start gap-2 rounded-lg border border-rose-500/40 bg-rose-500/10 p-3 text-sm text-rose-200">
            <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />
            <div className="break-words">{step.errorMessage}</div>
          </div>
        )}

        {review && (
          <Section
            title={step.kind === 'Review' ? 'Critic değerlendirmesi' : 'Son Critic değerlendirmesi'}
            icon={<ClipboardCheck className="h-3.5 w-3.5" />}
          >
            <ReviewCard review={review} />
          </Section>
        )}

        {reviewSteps.length > 0 && (
          <Section title="İnceleme geçmişi">
            <div className="flex flex-wrap gap-2">
              {reviewSteps.map((r) => {
                const score = reviewScores.get(r.id);
                return (
                  <button
                    type="button"
                    key={r.id}
                    onClick={() => {
                      onSelectStep(r.id);
                    }}
                    className="inline-flex items-center gap-1.5 rounded-lg bg-surface-900 px-2.5 py-1.5 font-mono text-xs text-slate-300 ring-1 ring-inset ring-white/10 hover:ring-amber-400/40"
                  >
                    #{r.iteration}
                    <span className={score !== undefined && score >= ACCEPT_SCORE ? 'text-emerald-300' : 'text-amber-300'}>
                      {score !== undefined ? `${score}/${MAX_SCORE}` : '…'}
                    </span>
                    <ChevronRight className="h-3 w-3 text-slate-600" aria-hidden />
                  </button>
                );
              })}
            </div>
          </Section>
        )}

        {parent && (
          <Section title="İncelenen görev">
            <button
              type="button"
              onClick={() => {
                onSelectStep(parent.id);
              }}
              className="flex w-full items-center gap-2 rounded-lg bg-surface-900 px-3 py-2 text-left text-sm text-slate-200 ring-1 ring-inset ring-white/10 hover:ring-sky-400/40"
            >
              {parent.title}
              <ChevronRight className="ml-auto h-4 w-4 text-slate-600" aria-hidden />
            </button>
          </Section>
        )}

        {step.instruction && (
          <Section title="Talimat">
            <p className="whitespace-pre-wrap text-sm text-slate-300">{step.instruction}</p>
          </Section>
        )}

        {step.lastFeedback && step.kind === 'Task' && (
          <Section title="Son geri bildirim" icon={<MessageSquareText className="h-3.5 w-3.5" />}>
            <div className="text-sm">
              <Markdown>{step.lastFeedback}</Markdown>
            </div>
          </Section>
        )}

        <Section title={step.kind === 'Synthesis' ? 'Nihai rapor' : 'Çıktı'}>
          {output ? (
            <Markdown>{output}</Markdown>
          ) : (
            <p className="text-sm italic text-slate-500">
              {step.status === 'Thinking' || step.status === 'Reviewing' ? 'Ajan çalışıyor…' : 'Henüz çıktı yok.'}
            </p>
          )}
        </Section>

        {thoughts.length > 0 && (
          <Section title={`Ajan düşünceleri (${thoughts.length})`}>
            <ol className="space-y-1.5 border-l border-surface-600 pl-3">
              {thoughts.map((t) => (
                <li key={t.sequence} className="text-[13px] text-slate-400">
                  <span className="mr-2 font-mono text-[10px] text-slate-600">#{t.sequence}</span>
                  {t.content}
                </li>
              ))}
            </ol>
          </Section>
        )}
      </div>
    </aside>
  );
}

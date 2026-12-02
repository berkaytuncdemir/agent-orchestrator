import { useState } from 'react';
import { Check, Loader2, Lock, OctagonX, RotateCcw } from 'lucide-react';
import type { HumanDecision } from '../../api/types';

/** Resolves to true when the API accepted the decision. */
export type DecisionHandler = (stepId: string, decision: HumanDecision, feedback?: string) => Promise<boolean>;

interface DecisionControlsProps {
  stepId: string;
  onDecision: DecisionHandler;
  /** Called after a decision was accepted by the API. */
  onDecided?: () => void;
  autoFocus?: boolean;
  /** When set, the caller may not decide (not the owner, not an Admin); explains why instead. */
  lockedReason?: string | null;
}

/** Approve / Revise (feedback required) / Abort controls for a step awaiting human approval. */
export function DecisionControls({
  stepId,
  onDecision,
  onDecided,
  autoFocus = false,
  lockedReason = null,
}: DecisionControlsProps) {
  const [feedback, setFeedback] = useState('');
  const [busy, setBusy] = useState<HumanDecision | null>(null);

  if (lockedReason) {
    return (
      <p className="flex items-start gap-2 rounded-lg border border-surface-600 bg-surface-950 px-3 py-2.5 text-sm text-slate-400">
        <Lock className="mt-0.5 h-4 w-4 shrink-0 text-slate-500" aria-hidden />
        {lockedReason}
      </p>
    );
  }

  const submit = async (decision: HumanDecision): Promise<void> => {
    setBusy(decision);
    try {
      if (await onDecision(stepId, decision, feedback.trim() || undefined)) {
        setFeedback('');
        onDecided?.();
      }
    } finally {
      setBusy(null);
    }
  };

  const spinner = (decision: HumanDecision) => busy === decision && <Loader2 className="h-4 w-4 animate-spin" aria-hidden />;

  return (
    <div className="space-y-3">
      <textarea
        value={feedback}
        onChange={(e) => {
          setFeedback(e.target.value);
        }}
        rows={3}
        maxLength={8000}
        autoFocus={autoFocus}
        placeholder="Geri bildirim (Revize iste için zorunlu; ajan bunu bir sonraki iterasyonda kullanır)"
        aria-label="Geri bildirim"
        className="w-full resize-y rounded-lg border border-surface-600 bg-surface-950 px-3 py-2 text-sm text-slate-200 placeholder:text-slate-600 focus:border-orange-400/60 focus:outline-none"
      />
      <div className="flex flex-wrap gap-2">
        <button
          type="button"
          disabled={busy !== null}
          onClick={() => void submit('Approve')}
          className="inline-flex items-center gap-1.5 rounded-lg bg-emerald-500/90 px-3 py-1.5 text-sm font-medium text-emerald-950 hover:bg-emerald-400 disabled:opacity-50"
        >
          {spinner('Approve') || <Check className="h-4 w-4" aria-hidden />}
          Onayla
        </button>
        <button
          type="button"
          disabled={busy !== null || feedback.trim().length === 0}
          onClick={() => void submit('Revise')}
          className="inline-flex items-center gap-1.5 rounded-lg bg-amber-500/15 px-3 py-1.5 text-sm font-medium text-amber-200 ring-1 ring-inset ring-amber-400/40 hover:bg-amber-500/25 disabled:opacity-40"
        >
          {spinner('Revise') || <RotateCcw className="h-4 w-4" aria-hidden />}
          Revize iste
        </button>
        <button
          type="button"
          disabled={busy !== null}
          onClick={() => void submit('Abort')}
          className="ml-auto inline-flex items-center gap-1.5 rounded-lg px-3 py-1.5 text-sm font-medium text-rose-300 ring-1 ring-inset ring-rose-500/40 hover:bg-rose-500/10 disabled:opacity-40"
        >
          {spinner('Abort') || <OctagonX className="h-4 w-4" aria-hidden />}
          Durdur
        </button>
      </div>
    </div>
  );
}

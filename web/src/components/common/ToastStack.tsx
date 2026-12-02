import { AlertTriangle, CheckCircle2, Info, X } from 'lucide-react';
import type { Toast, ToastTone } from '../../hooks/useToasts';

const TONE: Record<ToastTone, { icon: typeof Info; className: string }> = {
  error: { icon: AlertTriangle, className: 'border-rose-500/40 text-rose-200' },
  success: { icon: CheckCircle2, className: 'border-emerald-500/40 text-emerald-200' },
  info: { icon: Info, className: 'border-sky-500/40 text-sky-200' },
};

export function ToastStack({ toasts, onDismiss }: { toasts: Toast[]; onDismiss: (id: number) => void }) {
  return (
    <div
      className="pointer-events-none fixed bottom-4 left-1/2 z-50 flex w-full max-w-md -translate-x-1/2 flex-col gap-2 px-4"
      aria-live="assertive"
    >
      {toasts.map((toast) => {
        const tone = TONE[toast.tone];
        const Icon = tone.icon;
        return (
          <div
            key={toast.id}
            role={toast.tone === 'error' ? 'alert' : 'status'}
            className={`pointer-events-auto flex items-start gap-2 rounded-lg border bg-surface-850/95 px-3 py-2.5 text-sm shadow-xl shadow-black/50 backdrop-blur ${tone.className}`}
          >
            <Icon className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />
            <span className="flex-1">{toast.message}</span>
            <button
              type="button"
              onClick={() => {
                onDismiss(toast.id);
              }}
              aria-label="Kapat"
              className="rounded p-0.5 text-slate-500 hover:text-slate-200"
            >
              <X className="h-3.5 w-3.5" />
            </button>
          </div>
        );
      })}
    </div>
  );
}

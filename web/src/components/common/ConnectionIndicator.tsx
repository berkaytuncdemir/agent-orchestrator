import { RefreshCw } from 'lucide-react';
import type { HubStatus } from '../../hooks/useWorkflowHub';

const STATUS: Record<HubStatus, { label: string; dot: string; text: string }> = {
  connected: { label: 'Canlı', dot: 'bg-emerald-400 shadow-[0_0_8px_2px_rgba(52,211,153,0.5)]', text: 'text-emerald-300' },
  connecting: { label: 'Bağlanıyor', dot: 'bg-sky-400 animate-pulse', text: 'text-sky-300' },
  reconnecting: { label: 'Yeniden bağlanıyor', dot: 'bg-amber-400 animate-pulse', text: 'text-amber-300' },
  disconnected: { label: 'Bağlantı yok', dot: 'bg-rose-500', text: 'text-rose-300' },
};

interface ConnectionIndicatorProps {
  status: HubStatus;
  syncing: boolean;
  lastSyncedAt: number | null;
  onResync: () => void;
}

/** SignalR connection state plus a manual catch-up trigger. */
export function ConnectionIndicator({ status, syncing, lastSyncedAt, onResync }: ConnectionIndicatorProps) {
  const meta = STATUS[status];
  const synced = lastSyncedAt ? new Date(lastSyncedAt).toLocaleTimeString('tr-TR') : 'henüz yok';
  return (
    <div className="flex items-center gap-1 rounded-full border border-surface-600 bg-surface-950/80 py-0.5 pl-2.5 pr-1">
      <span className={`h-2 w-2 rounded-full ${meta.dot}`} aria-hidden />
      <span className={`text-[11px] font-medium ${meta.text}`} role="status" aria-live="polite">
        {meta.label}
      </span>
      <button
        type="button"
        onClick={onResync}
        title={`REST ile yeniden senkronize et · son senkron: ${synced}`}
        aria-label="Yeniden senkronize et"
        className="rounded-full p-1 text-slate-500 hover:bg-surface-700 hover:text-slate-200"
      >
        <RefreshCw className={`h-3 w-3 ${syncing ? 'animate-spin' : ''}`} />
      </button>
    </div>
  );
}

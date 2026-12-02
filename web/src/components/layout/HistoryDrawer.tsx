import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { AlertTriangle, Clock, Coins, History, Inbox, Loader2, Search, UserRound, X } from 'lucide-react';
import { api } from '../../api/client';
import type { WorkflowStatus, WorkflowSummary } from '../../api/types';
import { WORKFLOW_STATUS_META } from '../../lib/agents';
import { formatCost, formatLatency, formatRelative, formatTokens } from '../../lib/format';

interface HistoryDrawerProps {
  open: boolean;
  selectedId: string | null;
  /** Changes whenever a workflow is created or changes status; triggers a refresh. */
  version: number;
  onSelect: (id: string) => void;
  onClose: () => void;
}

const PAGE_SIZE = 25;
const FILTERS: { label: string; status: WorkflowStatus | null }[] = [
  { label: 'Tümü', status: null },
  { label: 'Onay bekliyor', status: 'AwaitingApproval' },
  { label: 'Çalışıyor', status: 'Running' },
  { label: 'Tamamlandı', status: 'Completed' },
  { label: 'Başarısız', status: 'Failed' },
  { label: 'İptal', status: 'Cancelled' },
];

/**
 * Slide-over list of persisted runs (SQLite via `GET /api/workflows`). Selecting a run restores
 * its canvas, terminal history and final report from the server.
 */
export function HistoryDrawer({ open, selectedId, version, onSelect, onClose }: HistoryDrawerProps) {
  const [status, setStatus] = useState<WorkflowStatus | null>(null);
  const [items, setItems] = useState<WorkflowSummary[]>([]);
  const [page, setPage] = useState(1);
  const [totalCount, setTotalCount] = useState(0);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [query, setQuery] = useState('');
  const [now, setNow] = useState(() => Date.now());
  const panelRef = useRef<HTMLDivElement>(null);

  // First page: reload on open, filter change and lifecycle events.
  useEffect(() => {
    if (!open) {
      return;
    }
    const abort = new AbortController();
    setLoading(true);
    const timer = setTimeout(() => {
      api
        .listWorkflows(1, PAGE_SIZE, status ?? undefined, abort.signal)
        .then((result) => {
          setItems(result.items);
          setPage(1);
          setTotalCount(result.totalCount);
          setError(null);
          setNow(Date.now());
        })
        .catch((e: unknown) => {
          if (!abort.signal.aborted) {
            setError(e instanceof Error ? e.message : 'Geçmiş yüklenemedi');
          }
        })
        .finally(() => {
          if (!abort.signal.aborted) {
            setLoading(false);
          }
        });
    }, 150);
    return () => {
      clearTimeout(timer);
      abort.abort();
    };
  }, [open, status, version]);

  useEffect(() => {
    if (!open) {
      return;
    }
    panelRef.current?.focus();
    const onKey = (e: KeyboardEvent): void => {
      if (e.key === 'Escape') {
        onClose();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('keydown', onKey);
    };
  }, [open, onClose]);

  const loadMore = useCallback(() => {
    setLoading(true);
    api
      .listWorkflows(page + 1, PAGE_SIZE, status ?? undefined)
      .then((result) => {
        setItems((current) => {
          const seen = new Set(current.map((i) => i.id));
          return [...current, ...result.items.filter((i) => !seen.has(i.id))];
        });
        setPage(result.page);
        setTotalCount(result.totalCount);
      })
      .catch((e: unknown) => {
        setError(e instanceof Error ? e.message : 'Geçmiş yüklenemedi');
      })
      .finally(() => {
        setLoading(false);
      });
  }, [page, status]);

  const visible = useMemo(() => {
    const needle = query.trim().toLocaleLowerCase('tr');
    return needle ? items.filter((i) => i.title.toLocaleLowerCase('tr').includes(needle)) : items;
  }, [items, query]);

  if (!open) {
    return null;
  }

  return (
    <div className="fixed inset-0 z-40 flex" role="dialog" aria-modal="true" aria-label="Geçmiş çalıştırmalar">
      <div
        ref={panelRef}
        tabIndex={-1}
        className="flex h-full w-[400px] max-w-[92vw] animate-slide-in-left flex-col border-r border-surface-600 bg-surface-900 shadow-2xl shadow-black/60 outline-none"
      >
        <header className="flex items-center gap-2 border-b border-surface-700 px-4 py-3">
          <History className="h-4 w-4 text-sky-300" aria-hidden />
          <h2 className="text-sm font-semibold text-slate-100">Geçmiş çalıştırmalar</h2>
          <span className="rounded bg-surface-700 px-1.5 font-mono text-[10px] text-slate-400">{totalCount}</span>
          <button
            type="button"
            onClick={onClose}
            aria-label="Kapat"
            className="ml-auto rounded-lg p-1 text-slate-500 hover:bg-surface-700 hover:text-slate-200"
          >
            <X className="h-4 w-4" />
          </button>
        </header>

        <div className="space-y-2 border-b border-surface-700 px-4 py-3">
          <label className="relative flex items-center">
            <Search className="pointer-events-none absolute left-2.5 h-3.5 w-3.5 text-slate-600" aria-hidden />
            <input
              value={query}
              onChange={(e) => {
                setQuery(e.target.value);
              }}
              placeholder="Hedefe göre ara…"
              aria-label="Geçmişte ara"
              className="h-8 w-full rounded-lg border border-surface-600 bg-surface-950 pl-8 pr-3 text-sm text-slate-200 placeholder:text-slate-600 focus:border-sky-500/60 focus:outline-none"
            />
          </label>
          <div className="flex flex-wrap gap-1" role="group" aria-label="Duruma göre filtrele">
            {FILTERS.map((f) => (
              <button
                type="button"
                key={f.label}
                aria-pressed={status === f.status}
                onClick={() => {
                  setStatus(f.status);
                }}
                className={`rounded-md px-2 py-0.5 text-[11px] ring-1 ring-inset ${
                  status === f.status
                    ? 'bg-surface-700 text-slate-100 ring-slate-500/60'
                    : 'text-slate-500 ring-surface-600 hover:text-slate-300'
                }`}
              >
                {f.label}
              </button>
            ))}
          </div>
        </div>

        {error && (
          <div className="mx-4 mt-3 flex items-start gap-2 rounded-lg bg-rose-500/10 p-2 text-xs text-rose-300">
            <AlertTriangle className="mt-0.5 h-3.5 w-3.5 shrink-0" aria-hidden />
            {error}
          </div>
        )}

        <ul className="flex-1 space-y-1 overflow-y-auto px-2 py-2">
          {!loading && visible.length === 0 && (
            <li className="flex flex-col items-center gap-2 px-4 py-10 text-center text-xs text-slate-500">
              <Inbox className="h-6 w-6" aria-hidden />
              {items.length === 0 ? 'Bu filtrede çalıştırma yok.' : 'Aramaya uyan çalıştırma yok.'}
            </li>
          )}
          {visible.map((item) => {
            const meta = WORKFLOW_STATUS_META[item.status];
            const StatusIcon = meta.icon;
            const selected = item.id === selectedId;
            return (
              <li key={item.id}>
                <button
                  type="button"
                  onClick={() => {
                    onSelect(item.id);
                    onClose();
                  }}
                  aria-current={selected ? 'true' : undefined}
                  className={`w-full rounded-lg px-3 py-2.5 text-left transition-colors ${
                    selected ? 'bg-surface-700 ring-1 ring-inset ring-sky-500/40' : 'hover:bg-surface-800'
                  }`}
                >
                  <div className="line-clamp-2 text-[13px] font-medium leading-snug text-slate-200">{item.title}</div>
                  <div className="mt-1.5 flex items-center gap-2">
                    <span
                      className={`inline-flex items-center gap-1 rounded-full px-1.5 py-0.5 text-[10px] font-semibold ring-1 ring-inset ${meta.pill}`}
                    >
                      <StatusIcon className={`h-2.5 w-2.5 ${meta.spin ? 'animate-spin' : ''}`} aria-hidden />
                      {meta.label}
                    </span>
                    <span className="font-mono text-[10px] text-slate-500">
                      {item.completedTaskCount}/{item.taskCount} görev
                    </span>
                    <span
                      className="ml-auto font-mono text-[10px] text-slate-500"
                      title={new Date(item.createdAtUtc).toLocaleString('tr-TR')}
                    >
                      {formatRelative(item.createdAtUtc, now)}
                    </span>
                  </div>
                  <div className="mt-1 flex items-center gap-3 font-mono text-[10px] text-slate-500">
                    <span title={item.model}>{item.provider}</span>
                    <span>{formatTokens(item.totalUsage.totalTokens)} tok</span>
                    <span className="flex items-center gap-0.5">
                      <Coins className="h-2.5 w-2.5" aria-hidden />
                      {formatCost(item.totalUsage.estimatedCostUsd)}
                    </span>
                    <span className="flex items-center gap-0.5">
                      <Clock className="h-2.5 w-2.5" aria-hidden />
                      {formatLatency(item.totalLatencyMs)}
                    </span>
                    {item.createdBy && (
                      <span className="ml-auto flex min-w-0 items-center gap-0.5" title={`Sahibi: ${item.createdBy}`}>
                        <UserRound className="h-2.5 w-2.5 shrink-0" aria-hidden />
                        <span className="truncate">{item.createdBy.replace(/^demo:/, '')}</span>
                      </span>
                    )}
                  </div>
                </button>
              </li>
            );
          })}
          {loading && (
            <li className="flex items-center justify-center gap-2 py-4 text-xs text-slate-500">
              <Loader2 className="h-3.5 w-3.5 animate-spin" aria-hidden />
              Yükleniyor…
            </li>
          )}
          {!loading && items.length < totalCount && (
            <li className="px-1 py-2">
              <button
                type="button"
                onClick={loadMore}
                className="w-full rounded-lg py-2 text-xs text-slate-400 ring-1 ring-inset ring-surface-600 hover:bg-surface-800 hover:text-slate-200"
              >
                Daha fazla yükle ({totalCount - items.length} kaldı)
              </button>
            </li>
          )}
        </ul>
      </div>
      <button type="button" aria-label="Geçmişi kapat" onClick={onClose} className="flex-1 bg-black/50 backdrop-blur-[1px]" />
    </div>
  );
}

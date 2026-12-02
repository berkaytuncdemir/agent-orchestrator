import { memo, useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { ArrowDownToLine, ChevronRight, Crosshair, Search, X } from 'lucide-react';
import type { AgentMessage, AgentRole, CircuitBreakerTrippedEvent, MessageType } from '../../api/types';
import { AGENT_ROLES } from '../../api/types';
import { ROLE_META } from '../../lib/agents';
import { formatLatency, formatTokens } from '../../lib/format';

type EntryKind = MessageType | 'CircuitBreaker';

interface LogEntry {
  key: string;
  at: string;
  sequence: number;
  kind: EntryKind;
  from: AgentRole;
  to: AgentRole | null;
  stepId: string | null;
  content: string;
  tokens: number;
  latencyMs: number | null;
}

interface TerminalPanelProps {
  messages: AgentMessage[];
  trips: Record<string, CircuitBreakerTrippedEvent>;
  onSelectStep: (stepId: string) => void;
}

const KINDS: { kind: EntryKind; label: string; className: string }[] = [
  { kind: 'Thought', label: 'thought', className: 'text-slate-400' },
  { kind: 'Handoff', label: 'handoff', className: 'text-sky-300' },
  { kind: 'Output', label: 'output', className: 'text-emerald-300' },
  { kind: 'Review', label: 'review', className: 'text-amber-300' },
  { kind: 'HumanFeedback', label: 'human', className: 'text-rose-300' },
  { kind: 'System', label: 'system', className: 'text-slate-300' },
  { kind: 'Warning', label: 'warning', className: 'text-orange-300' },
  { kind: 'Error', label: 'error', className: 'text-rose-400' },
  { kind: 'CircuitBreaker', label: 'breaker', className: 'text-yellow-300' },
];
const KIND_META = new Map(KINDS.map((k) => [k.kind, k]));
const ACTION_TEXT: Record<CircuitBreakerTrippedEvent['action'], string> = {
  AcceptLastOutput: 'son çıktı kabul edildi',
  EscalateToHuman: 'insana yönlendirildi',
  FailWorkflow: 'iş akışı durduruldu',
};
const MAX_RENDERED = 1500;

function timestamp(iso: string): string {
  const date = new Date(iso);
  const time = date.toLocaleTimeString('tr-TR', { hour: '2-digit', minute: '2-digit', second: '2-digit' });
  return `${time}.${String(date.getMilliseconds()).padStart(3, '0')}`;
}

function toEntries(messages: AgentMessage[], trips: Record<string, CircuitBreakerTrippedEvent>): LogEntry[] {
  const entries: LogEntry[] = messages.map((m) => ({
    key: `m${m.sequence}`,
    at: m.createdAtUtc,
    sequence: m.sequence,
    kind: m.type,
    from: m.from,
    to: m.to,
    stepId: m.stepId,
    content: m.content,
    tokens: m.usage.totalTokens,
    latencyMs: m.latencyMs,
  }));
  for (const trip of Object.values(trips)) {
    entries.push({
      key: `cb${trip.stepId}`,
      at: trip.occurredAtUtc,
      sequence: Number.MAX_SAFE_INTEGER,
      kind: 'CircuitBreaker',
      from: 'System',
      to: trip.role,
      stepId: trip.stepId,
      content: `Devre kesici tetiklendi: ${trip.revisionCount}/${trip.maxRevisions} revizyon, ${ACTION_TEXT[trip.action]}.`,
      tokens: 0,
      latencyMs: null,
    });
  }
  return entries.sort((a, b) => a.at.localeCompare(b.at) || a.sequence - b.sequence);
}

function Chip({
  active,
  onClick,
  children,
  title,
}: {
  active: boolean;
  onClick: () => void;
  children: ReactNode;
  title?: string;
}) {
  return (
    <button
      type="button"
      onClick={onClick}
      aria-pressed={active}
      title={title}
      className={`inline-flex items-center gap-1 rounded-md px-1.5 py-0.5 font-mono text-[10px] ring-1 ring-inset transition-colors ${
        active ? 'bg-surface-700 text-slate-100 ring-slate-500/60' : 'text-slate-600 ring-surface-600 hover:text-slate-300'
      }`}
    >
      {children}
    </button>
  );
}

const LogLine = memo(function LogLine({ entry, onSelectStep }: { entry: LogEntry; onSelectStep: (stepId: string) => void }) {
  const [expanded, setExpanded] = useState(false);
  const kind = KIND_META.get(entry.kind);
  const role = ROLE_META[entry.from];
  const firstLine = entry.content.split('\n', 1)[0] ?? '';
  const multiline = entry.content.length > firstLine.length || firstLine.length > 220;
  const isAlert = entry.kind === 'Warning' || entry.kind === 'Error' || entry.kind === 'CircuitBreaker';

  return (
    <li className={`group px-3 py-0.5 hover:bg-white/[0.03] ${isAlert ? 'bg-orange-500/[0.04]' : ''}`}>
      <div className="flex items-start gap-2">
        <span className="shrink-0 text-slate-600">{timestamp(entry.at)}</span>
        <span className={`w-[150px] shrink-0 truncate ${role.text}`}>
          {role.label}
          {entry.to && <span className="text-slate-600"> → {ROLE_META[entry.to].label}</span>}
        </span>
        <span className={`w-[58px] shrink-0 ${kind?.className ?? 'text-slate-400'}`}>{kind?.label ?? entry.kind}</span>
        <button
          type="button"
          disabled={!multiline}
          onClick={() => {
            setExpanded((v) => !v);
          }}
          className={`flex min-w-0 flex-1 items-start gap-1 text-left ${multiline ? 'cursor-pointer' : 'cursor-text'} ${
            entry.kind === 'Thought' ? 'italic text-slate-400' : 'text-slate-200'
          }`}
        >
          {multiline && (
            <ChevronRight
              className={`mt-0.5 h-3 w-3 shrink-0 text-slate-600 transition-transform ${expanded ? 'rotate-90' : ''}`}
              aria-hidden
            />
          )}
          {expanded ? (
            <span className="whitespace-pre-wrap break-words">{entry.content}</span>
          ) : (
            <span className="truncate">{firstLine}</span>
          )}
        </button>
        {(entry.tokens > 0 || entry.latencyMs !== null) && (
          <span className="shrink-0 text-slate-600">
            {entry.tokens > 0 && `${formatTokens(entry.tokens)} tok`}
            {entry.latencyMs !== null && ` · ${formatLatency(entry.latencyMs)}`}
          </span>
        )}
        {entry.stepId && (
          <button
            type="button"
            onClick={() => {
              if (entry.stepId) {
                onSelectStep(entry.stepId);
              }
            }}
            title="Adımı kanvasta aç"
            aria-label="Adımı kanvasta aç"
            className="shrink-0 rounded p-0.5 text-slate-600 opacity-0 hover:text-sky-300 focus:opacity-100 group-hover:opacity-100"
          >
            <Crosshair className="h-3 w-3" />
          </button>
        )}
      </div>
    </li>
  );
});

/** Live, filterable event log of agent thoughts, hand-offs, reviews, warnings and breaker trips. */
export function TerminalPanel({ messages, trips, onSelectStep }: TerminalPanelProps) {
  const [roles, setRoles] = useState<ReadonlySet<AgentRole>>(() => new Set(AGENT_ROLES));
  const [kinds, setKinds] = useState<ReadonlySet<EntryKind>>(() => new Set(KINDS.map((k) => k.kind)));
  const [query, setQuery] = useState('');
  const [follow, setFollow] = useState(true);
  const scrollRef = useRef<HTMLDivElement>(null);

  const entries = useMemo(() => toEntries(messages, trips), [messages, trips]);
  const filtered = useMemo(() => {
    const needle = query.trim().toLocaleLowerCase('tr');
    const result = entries.filter(
      (e) => roles.has(e.from) && kinds.has(e.kind) && (needle === '' || e.content.toLocaleLowerCase('tr').includes(needle)),
    );
    return result.length > MAX_RENDERED ? result.slice(-MAX_RENDERED) : result;
  }, [entries, roles, kinds, query]);

  useLayoutEffect(() => {
    const el = scrollRef.current;
    if (follow && el) {
      el.scrollTop = el.scrollHeight;
    }
  }, [filtered, follow]);

  // Re-enable following when the log is reset (another run selected).
  const isEmpty = messages.length === 0;
  useEffect(() => {
    if (isEmpty) {
      setFollow(true);
    }
  }, [isEmpty]);

  const toggle = <T,>(set: ReadonlySet<T>, value: T): Set<T> => {
    const next = new Set(set);
    if (next.has(value)) {
      next.delete(value);
    } else {
      next.add(value);
    }
    return next;
  };

  const kindCounts = useMemo(() => {
    const counts = new Map<EntryKind, number>();
    for (const e of entries) {
      counts.set(e.kind, (counts.get(e.kind) ?? 0) + 1);
    }
    return counts;
  }, [entries]);

  return (
    <div className="flex h-full min-h-0 flex-col">
      <div className="flex flex-wrap items-center gap-x-3 gap-y-1.5 border-b border-surface-700 px-3 py-1.5">
        <div className="flex flex-wrap items-center gap-1" role="group" aria-label="Role göre filtrele">
          {AGENT_ROLES.map((role) => (
            <Chip
              key={role}
              active={roles.has(role)}
              onClick={() => {
                setRoles((r) => toggle(r, role));
              }}
            >
              <span className="h-1.5 w-1.5 rounded-full" style={{ background: ROLE_META[role].hex }} aria-hidden />
              {ROLE_META[role].label}
            </Chip>
          ))}
        </div>
        <span className="h-4 w-px bg-surface-600" aria-hidden />
        <div className="flex flex-wrap items-center gap-1" role="group" aria-label="Mesaj tipine göre filtrele">
          {KINDS.map((k) => (
            <Chip
              key={k.kind}
              active={kinds.has(k.kind)}
              title={`${kindCounts.get(k.kind) ?? 0} kayıt`}
              onClick={() => {
                setKinds((s) => toggle(s, k.kind));
              }}
            >
              <span className={kinds.has(k.kind) ? k.className : ''}>{k.label}</span>
              <span className="text-slate-600">{kindCounts.get(k.kind) ?? 0}</span>
            </Chip>
          ))}
        </div>
        <div className="ml-auto flex items-center gap-2">
          <label className="relative flex items-center">
            <Search className="pointer-events-none absolute left-2 h-3 w-3 text-slate-600" aria-hidden />
            <input
              value={query}
              onChange={(e) => {
                setQuery(e.target.value);
              }}
              placeholder="ara…"
              aria-label="Günlükte ara"
              className="h-6 w-40 rounded-md border border-surface-600 bg-surface-950 pl-6 pr-6 font-mono text-[11px] text-slate-200 placeholder:text-slate-600 focus:border-sky-500/60 focus:outline-none"
            />
            {query && (
              <button
                type="button"
                onClick={() => {
                  setQuery('');
                }}
                aria-label="Aramayı temizle"
                className="absolute right-1.5 text-slate-500 hover:text-slate-200"
              >
                <X className="h-3 w-3" />
              </button>
            )}
          </label>
          <button
            type="button"
            onClick={() => {
              setFollow((f) => !f);
            }}
            aria-pressed={follow}
            title="Yeni kayıtları takip et"
            className={`inline-flex h-6 items-center gap-1 rounded-md px-2 text-[11px] ring-1 ring-inset ${
              follow ? 'bg-sky-500/15 text-sky-300 ring-sky-500/40' : 'text-slate-500 ring-surface-600 hover:text-slate-300'
            }`}
          >
            <ArrowDownToLine className="h-3 w-3" aria-hidden />
            takip
          </button>
        </div>
      </div>

      <div
        ref={scrollRef}
        onScroll={(e) => {
          const el = e.currentTarget;
          const atBottom = el.scrollHeight - el.scrollTop - el.clientHeight < 24;
          if (atBottom !== follow) {
            setFollow(atBottom);
          }
        }}
        className="min-h-0 flex-1 overflow-y-auto bg-surface-950/80 py-1 font-mono text-[11.5px] leading-5"
        role="log"
        aria-live="polite"
        aria-label="Canlı olay günlüğü"
      >
        {filtered.length === 0 ? (
          <div className="flex h-full items-center justify-center text-xs text-slate-600">
            {entries.length === 0 ? 'Henüz kayıt yok.' : 'Filtrelere uyan kayıt yok.'}
          </div>
        ) : (
          <ol>
            {filtered.map((entry) => (
              <LogLine key={entry.key} entry={entry} onSelectStep={onSelectStep} />
            ))}
          </ol>
        )}
      </div>
    </div>
  );
}

import { useCallback, useEffect, useRef, useState, type PointerEvent as ReactPointerEvent } from 'react';
import { BarChart3, ChevronDown, ChevronUp, SquareTerminal } from 'lucide-react';
import type { AgentMessage, CircuitBreakerTrippedEvent, WorkflowDetail } from '../../api/types';
import { AnalyticsPanel } from './AnalyticsPanel';
import { TerminalPanel } from './TerminalPanel';

type DockTab = 'terminal' | 'analytics';

interface BottomDockProps {
  workflow: WorkflowDetail;
  messages: AgentMessage[];
  trips: Record<string, CircuitBreakerTrippedEvent>;
  onSelectStep: (stepId: string) => void;
}

const STORAGE_KEY = 'agent-orchestrator.dock';
const MIN_HEIGHT = 180;
const DEFAULT_HEIGHT = 320;

interface DockPrefs {
  open: boolean;
  tab: DockTab;
  height: number;
}

// Browser storage only remembers a per-viewer layout preference; it can be unavailable
// (private mode, blocked storage), so every access falls back to defaults.
function loadPrefs(): DockPrefs {
  const fallback: DockPrefs = { open: true, tab: 'terminal', height: DEFAULT_HEIGHT };
  try {
    const raw = window.localStorage.getItem(STORAGE_KEY);
    if (!raw) {
      return fallback;
    }
    const parsed = JSON.parse(raw) as Partial<DockPrefs>;
    return {
      open: typeof parsed.open === 'boolean' ? parsed.open : fallback.open,
      tab: parsed.tab === 'analytics' ? 'analytics' : 'terminal',
      height: typeof parsed.height === 'number' ? parsed.height : fallback.height,
    };
  } catch {
    return fallback;
  }
}

function savePrefs(prefs: DockPrefs): void {
  try {
    window.localStorage.setItem(STORAGE_KEY, JSON.stringify(prefs));
  } catch {
    // Preference persistence is best-effort.
  }
}

const maxHeight = (): number => Math.max(MIN_HEIGHT, Math.round(window.innerHeight * 0.7));
const clampHeight = (h: number): number => Math.min(maxHeight(), Math.max(MIN_HEIGHT, Math.round(h)));

/** Collapsible, resizable bottom dock hosting the live terminal and the analytics view. */
export function BottomDock({ workflow, messages, trips, onSelectStep }: BottomDockProps) {
  const [prefs, setPrefs] = useState<DockPrefs>(() => {
    const loaded = loadPrefs();
    return { ...loaded, height: clampHeight(loaded.height) };
  });
  const drag = useRef<{ startY: number; startHeight: number } | null>(null);

  useEffect(() => {
    savePrefs(prefs);
  }, [prefs]);

  const onPointerDown = useCallback(
    (e: ReactPointerEvent<HTMLDivElement>) => {
      drag.current = { startY: e.clientY, startHeight: prefs.height };
      e.currentTarget.setPointerCapture(e.pointerId);
    },
    [prefs.height],
  );

  const onPointerMove = useCallback((e: ReactPointerEvent<HTMLDivElement>) => {
    const state = drag.current;
    if (state) {
      const height = clampHeight(state.startHeight + (state.startY - e.clientY));
      setPrefs((p) => ({ ...p, height, open: true }));
    }
  }, []);

  const endDrag = useCallback(() => {
    drag.current = null;
  }, []);

  const select = (tab: DockTab): void => {
    setPrefs((p) => ({ ...p, tab, open: p.tab === tab ? !p.open : true }));
  };

  const tabClass = (tab: DockTab): string =>
    `inline-flex h-8 items-center gap-1.5 border-b-2 px-3 text-xs font-medium transition-colors ${
      prefs.tab === tab && prefs.open ? 'border-sky-400 text-slate-100' : 'border-transparent text-slate-500 hover:text-slate-300'
    }`;

  return (
    <section
      className="relative flex shrink-0 flex-col border-t border-surface-700 bg-surface-900"
      style={{ height: prefs.open ? prefs.height : undefined }}
      aria-label="Telemetri paneli"
    >
      {prefs.open && (
        <div
          role="separator"
          aria-orientation="horizontal"
          aria-label="Panel yüksekliğini ayarla"
          onPointerDown={onPointerDown}
          onPointerMove={onPointerMove}
          onPointerUp={endDrag}
          onPointerCancel={endDrag}
          className="absolute inset-x-0 -top-1 z-10 h-2 cursor-row-resize hover:bg-sky-500/30"
        />
      )}
      <div className="flex items-center border-b border-surface-700 pl-1 pr-2" role="tablist">
        <button
          type="button"
          role="tab"
          aria-selected={prefs.tab === 'terminal'}
          className={tabClass('terminal')}
          onClick={() => {
            select('terminal');
          }}
        >
          <SquareTerminal className="h-3.5 w-3.5" aria-hidden />
          Terminal
          <span className="rounded bg-surface-700 px-1 font-mono text-[10px] text-slate-400">{messages.length}</span>
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={prefs.tab === 'analytics'}
          className={tabClass('analytics')}
          onClick={() => {
            select('analytics');
          }}
        >
          <BarChart3 className="h-3.5 w-3.5" aria-hidden />
          Analitik
        </button>
        <button
          type="button"
          onClick={() => {
            setPrefs((p) => ({ ...p, open: !p.open }));
          }}
          aria-label={prefs.open ? 'Paneli daralt' : 'Paneli genişlet'}
          aria-expanded={prefs.open}
          className="ml-auto rounded p-1 text-slate-500 hover:bg-surface-700 hover:text-slate-200"
        >
          {prefs.open ? <ChevronDown className="h-4 w-4" /> : <ChevronUp className="h-4 w-4" />}
        </button>
      </div>
      {prefs.open && (
        <div className="min-h-0 flex-1" role="tabpanel">
          {prefs.tab === 'terminal' ? (
            <TerminalPanel messages={messages} trips={trips} onSelectStep={onSelectStep} />
          ) : (
            <AnalyticsPanel workflow={workflow} trips={trips} onSelectStep={onSelectStep} />
          )}
        </div>
      )}
    </section>
  );
}

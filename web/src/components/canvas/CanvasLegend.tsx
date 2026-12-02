import { ROLE_META } from '../../lib/agents';

const ROLES = ['Orchestrator', 'Researcher', 'Architect', 'Critic'] as const;

/** Colour key for agent roles and edge styles. */
export function CanvasLegend() {
  return (
    <div className="pointer-events-none absolute bottom-4 left-16 z-10 hidden items-center gap-3 rounded-lg border border-surface-600 bg-surface-900/90 px-3 py-1.5 text-[10px] text-slate-400 backdrop-blur md:flex">
      {ROLES.map((role) => (
        <span key={role} className="flex items-center gap-1.5">
          <span className="h-2 w-2 rounded-full" style={{ background: ROLE_META[role].hex }} aria-hidden />
          {ROLE_META[role].label}
        </span>
      ))}
      <span className="h-3 w-px bg-surface-600" aria-hidden />
      <span className="flex items-center gap-1.5">
        <svg width="22" height="6" aria-hidden>
          <line x1="0" y1="3" x2="22" y2="3" stroke="#f59e0b" strokeWidth="1.6" strokeDasharray="6 5" />
        </svg>
        revizyon döngüsü
      </span>
    </div>
  );
}

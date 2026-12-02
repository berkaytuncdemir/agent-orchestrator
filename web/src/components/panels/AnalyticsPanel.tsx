import { useMemo, type ReactNode } from 'react';
import { Bar, BarChart, CartesianGrid, Cell, ResponsiveContainer, Tooltip, XAxis, YAxis, type TooltipProps } from 'recharts';
import { Activity, Clock, Coins, RotateCcw, Zap } from 'lucide-react';
import type { CircuitBreakerTrippedEvent, WorkflowDetail } from '../../api/types';
import { ROLE_META } from '../../lib/agents';
import { computeAnalytics, LLM_ROLES, type RoleTotals, type StepLatency } from '../../lib/analytics';
import { formatCost, formatLatency, formatTokens } from '../../lib/format';

interface AnalyticsPanelProps {
  workflow: WorkflowDetail;
  trips: Record<string, CircuitBreakerTrippedEvent>;
  onSelectStep: (stepId: string) => void;
}

// Chart chrome stays recessive: text tokens for labels, a faint grid, no axis lines.
const AXIS_TICK = { fill: '#94a3b8', fontSize: 11 };
const GRID_STROKE = '#1e2531';
const CURSOR_FILL = 'rgba(148, 163, 184, 0.08)';

function StatTile({
  icon,
  label,
  value,
  detail,
  wide = false,
}: {
  icon: ReactNode;
  label: string;
  value: string;
  detail?: string;
  wide?: boolean;
}) {
  return (
    <div
      className={`${wide ? 'col-span-2' : ''} flex min-w-0 flex-col justify-center rounded-lg bg-surface-900 px-3 py-1.5 ring-1 ring-inset ring-white/5`}
    >
      <div className="flex items-center gap-1.5 truncate text-[10px] font-semibold uppercase tracking-wider text-slate-500">
        {icon}
        {label}
      </div>
      <div className="font-mono text-base font-semibold leading-6 text-slate-100">{value}</div>
      {detail && <div className="truncate font-mono text-[10px] text-slate-500">{detail}</div>}
    </div>
  );
}

function ChartCard({ title, subtitle, children }: { title: string; subtitle: string; children: ReactNode }) {
  return (
    <section className="flex h-[220px] min-h-0 min-w-0 flex-col rounded-lg bg-surface-900 px-3 pb-2 pt-2 ring-1 ring-inset ring-white/5 xl:h-full">
      <h3 className="text-xs font-semibold text-slate-200">{title}</h3>
      <p className="truncate text-[10px] text-slate-500">{subtitle}</p>
      {/* Absolutely positioned plot area: ResponsiveContainer always measures a definite box. */}
      <div className="relative mt-1 min-h-0 flex-1">
        <div className="absolute inset-0 flex flex-col">{children}</div>
      </div>
    </section>
  );
}

function TooltipShell({ children }: { children: ReactNode }) {
  return (
    <div className="rounded-lg border border-surface-600 bg-surface-850/95 px-3 py-2 text-xs shadow-xl shadow-black/50 backdrop-blur">
      {children}
    </div>
  );
}

function Swatch({ color }: { color: string }) {
  return <span className="inline-block h-2.5 w-2.5 shrink-0 rounded-sm" style={{ background: color }} aria-hidden />;
}

function RoleTooltip({ active, payload }: TooltipProps<number, string>) {
  const row = active ? (payload?.[0]?.payload as RoleTotals | undefined) : undefined;
  if (!row) {
    return null;
  }
  return (
    <TooltipShell>
      <div className="mb-1 flex items-center gap-1.5 font-semibold text-slate-100">
        <Swatch color={ROLE_META[row.role].hex} />
        {ROLE_META[row.role].label}
      </div>
      <div className="grid grid-cols-[auto_auto] gap-x-3 font-mono text-slate-300">
        <span className="text-slate-500">toplam</span>
        <span className="text-right">{formatTokens(row.totalTokens)} tok</span>
        <span className="text-slate-500">prompt</span>
        <span className="text-right">{formatTokens(row.promptTokens)}</span>
        <span className="text-slate-500">completion</span>
        <span className="text-right">{formatTokens(row.completionTokens)}</span>
        <span className="text-slate-500">maliyet</span>
        <span className="text-right">{formatCost(row.costUsd)}</span>
        <span className="text-slate-500">gecikme</span>
        <span className="text-right">{formatLatency(row.latencyMs)}</span>
        <span className="text-slate-500">adım</span>
        <span className="text-right">{row.steps}</span>
      </div>
    </TooltipShell>
  );
}

function StepTooltip({ active, payload }: TooltipProps<number, string>) {
  const row = active ? (payload?.[0]?.payload as StepLatency | undefined) : undefined;
  if (!row) {
    return null;
  }
  return (
    <TooltipShell>
      <div className="mb-1 flex max-w-[260px] items-center gap-1.5 font-semibold text-slate-100">
        <Swatch color={ROLE_META[row.role].hex} />
        <span className="truncate">{row.title}</span>
      </div>
      <div className="grid grid-cols-[auto_auto] gap-x-3 font-mono text-slate-300">
        <span className="text-slate-500">gecikme</span>
        <span className="text-right">{formatLatency(row.latencyMs)}</span>
        <span className="text-slate-500">token</span>
        <span className="text-right">{formatTokens(row.totalTokens)}</span>
        <span className="text-slate-500">maliyet</span>
        <span className="text-right">{formatCost(row.costUsd)}</span>
      </div>
      <div className="mt-1 text-[10px] text-slate-500">Tıklayınca adımı açar</div>
    </TooltipShell>
  );
}

function RoleBars({
  data,
  dataKey,
  format,
}: {
  data: RoleTotals[];
  dataKey: 'totalTokens' | 'costUsd';
  format: (v: number) => string;
}) {
  return (
    <ResponsiveContainer width="100%" height="100%">
      <BarChart data={data} layout="vertical" margin={{ top: 4, right: 56, bottom: 0, left: 0 }} barCategoryGap={6}>
        <CartesianGrid horizontal={false} stroke={GRID_STROKE} />
        <XAxis type="number" hide />
        <YAxis type="category" dataKey="role" tick={AXIS_TICK} axisLine={false} tickLine={false} width={88} />
        <Tooltip content={<RoleTooltip />} cursor={{ fill: CURSOR_FILL }} isAnimationActive={false} />
        <Bar
          dataKey={dataKey}
          radius={[0, 4, 4, 0]}
          maxBarSize={18}
          isAnimationActive={false}
          label={{ position: 'right', fill: '#cbd5e1', fontSize: 11, formatter: (value: number) => format(value) }}
        >
          {data.map((row) => (
            <Cell key={row.role} fill={ROLE_META[row.role].hex} />
          ))}
        </Bar>
      </BarChart>
    </ResponsiveContainer>
  );
}

/** Token, cost and latency analytics derived live from the workflow projection. */
export function AnalyticsPanel({ workflow, trips, onSelectStep }: AnalyticsPanelProps) {
  const analytics = useMemo(() => computeAnalytics(workflow, trips), [workflow, trips]);
  const usedRoles = useMemo(() => LLM_ROLES.filter((role) => analytics.steps.some((s) => s.role === role)), [analytics.steps]);

  return (
    <div className="grid h-full min-h-0 grid-cols-1 gap-3 overflow-y-auto p-3 xl:grid-cols-[260px_minmax(0,1fr)_minmax(0,1fr)_minmax(0,1.6fr)] xl:grid-rows-[minmax(0,1fr)] xl:overflow-hidden">
      <div className="grid grid-cols-2 gap-2 xl:auto-rows-fr">
        <StatTile
          wide
          icon={<Activity className="h-3 w-3" />}
          label="Token"
          value={formatTokens(analytics.totalTokens)}
          detail={`${formatTokens(analytics.promptTokens)} prompt · ${formatTokens(analytics.completionTokens)} compl.`}
        />
        <StatTile icon={<Coins className="h-3 w-3" />} label="Tahmini maliyet" value={formatCost(analytics.costUsd)} />
        <StatTile icon={<Clock className="h-3 w-3" />} label="LLM gecikmesi" value={formatLatency(analytics.latencyMs)} />
        <StatTile
          icon={<RotateCcw className="h-3 w-3" />}
          label="Revizyon"
          value={String(analytics.revisions)}
          detail={`${analytics.completedSteps}/${analytics.totalSteps} adım tamamlandı`}
        />
        <StatTile
          icon={<Zap className="h-3 w-3" />}
          label="Devre kesici"
          value={String(analytics.breakerTrips)}
          detail="tetiklenen görev"
        />
      </div>

      <ChartCard title="Rol bazında token" subtitle="Toplam token (prompt + completion)">
        <RoleBars data={analytics.byRole} dataKey="totalTokens" format={formatTokens} />
      </ChartCard>

      <ChartCard title="Rol bazında maliyet" subtitle="Tahmini USD, model fiyat kataloğuna göre">
        <RoleBars data={analytics.byRole} dataKey="costUsd" format={formatCost} />
      </ChartCard>

      <ChartCard title="Adım bazında gecikme" subtitle="Her adımdaki LLM çağrılarının toplam süresi (ms)">
        <>
          <div className="min-h-0 flex-1">
            {analytics.steps.length === 0 ? (
              <div className="flex h-full items-center justify-center text-xs text-slate-500">Henüz LLM çağrısı yok.</div>
            ) : (
              <ResponsiveContainer width="100%" height="100%">
                <BarChart data={analytics.steps} margin={{ top: 6, right: 4, bottom: 0, left: 0 }} barCategoryGap={2}>
                  <CartesianGrid vertical={false} stroke={GRID_STROKE} />
                  <XAxis
                    dataKey="label"
                    tick={{ ...AXIS_TICK, fontSize: 10 }}
                    axisLine={false}
                    tickLine={false}
                    interval="preserveStartEnd"
                  />
                  <YAxis
                    tick={AXIS_TICK}
                    axisLine={false}
                    tickLine={false}
                    width={44}
                    tickFormatter={(v: number) => (v >= 1000 ? `${(v / 1000).toFixed(1)}s` : `${v}`)}
                  />
                  <Tooltip content={<StepTooltip />} cursor={{ fill: CURSOR_FILL }} isAnimationActive={false} />
                  <Bar
                    dataKey="latencyMs"
                    radius={[4, 4, 0, 0]}
                    maxBarSize={28}
                    isAnimationActive={false}
                    className="cursor-pointer"
                    onClick={(entry: StepLatency) => {
                      onSelectStep(entry.stepId);
                    }}
                  >
                    {analytics.steps.map((row) => (
                      <Cell key={row.stepId} fill={ROLE_META[row.role].hex} />
                    ))}
                  </Bar>
                </BarChart>
              </ResponsiveContainer>
            )}
          </div>
          {usedRoles.length > 0 && (
            <ul className="mt-1 flex flex-wrap gap-x-3 gap-y-1 text-[10px] text-slate-400" aria-label="Renk açıklaması">
              {usedRoles.map((role) => (
                <li key={role} className="flex items-center gap-1.5">
                  <Swatch color={ROLE_META[role].hex} />
                  {ROLE_META[role].label}
                </li>
              ))}
            </ul>
          )}
        </>
      </ChartCard>
    </div>
  );
}

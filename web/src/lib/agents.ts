import {
  Brain,
  CheckCircle2,
  Circle,
  CircleSlash,
  Compass,
  Hand,
  Loader2,
  type LucideIcon,
  Network,
  ScanSearch,
  Scale,
  Server,
  UserRound,
  XCircle,
} from 'lucide-react';
import type { AgentRole, AgentStepKind, AgentStepStatus, WorkflowStatus } from '../api/types';

export interface RoleMeta {
  label: string;
  description: string;
  icon: LucideIcon;
  /** Tailwind text colour for icons and accents. */
  text: string;
  /** Tailwind classes for the icon chip. */
  chip: string;
  /**
   * Series colour used for glows, edges, the minimap and charts. Validated as a categorical
   * palette on the dark surface (OKLCH lightness band, chroma floor, CVD-safe adjacent order:
   * Orchestrator → Researcher → Architect → Critic).
   */
  hex: string;
}

export const ROLE_META: Record<AgentRole, RoleMeta> = {
  Orchestrator: {
    label: 'Orchestrator',
    description: 'Hedefi görevlere böler ve sonuçları sentezler',
    icon: Compass,
    text: 'text-sky-300',
    chip: 'bg-sky-500/15 text-sky-300 ring-sky-400/30',
    hex: '#338ced',
  },
  Researcher: {
    label: 'Researcher',
    description: 'Gereksinim, analiz ve risk araştırması',
    icon: Brain,
    text: 'text-orange-300',
    chip: 'bg-orange-500/15 text-orange-300 ring-orange-400/30',
    hex: '#e76624',
  },
  Architect: {
    label: 'Architect',
    description: 'Veri modeli, mimari ve API tasarımı',
    icon: Network,
    text: 'text-teal-300',
    chip: 'bg-teal-500/15 text-teal-300 ring-teal-400/30',
    hex: '#00a888',
  },
  Critic: {
    label: 'Critic',
    description: 'Çıktıyı puanlar, gerekirse revizyon ister',
    icon: Scale,
    text: 'text-amber-300',
    chip: 'bg-amber-500/15 text-amber-300 ring-amber-400/30',
    hex: '#d28e05',
  },
  Human: {
    label: 'İnsan',
    description: 'Onay ve geri bildirim',
    icon: UserRound,
    text: 'text-rose-300',
    chip: 'bg-rose-500/15 text-rose-300 ring-rose-400/30',
    hex: '#fb7185',
  },
  System: {
    label: 'Sistem',
    description: 'Orkestrasyon motoru',
    icon: Server,
    text: 'text-slate-300',
    chip: 'bg-slate-500/15 text-slate-300 ring-slate-400/30',
    hex: '#94a3b8',
  },
};

export const KIND_LABEL: Record<AgentStepKind, string> = {
  Planning: 'Planlama',
  Task: 'Görev',
  Review: 'İnceleme',
  Synthesis: 'Sentez',
};

export interface StatusMeta {
  label: string;
  icon: LucideIcon;
  pill: string;
  spin?: boolean;
}

export const STEP_STATUS_META: Record<AgentStepStatus, StatusMeta> = {
  Idle: { label: 'Idle', icon: Circle, pill: 'bg-slate-500/10 text-slate-400 ring-slate-500/30' },
  Thinking: { label: 'Thinking', icon: Loader2, pill: 'bg-sky-500/15 text-sky-300 ring-sky-400/40', spin: true },
  Reviewing: { label: 'Reviewing', icon: ScanSearch, pill: 'bg-amber-500/15 text-amber-300 ring-amber-400/40' },
  AwaitingApproval: { label: 'AwaitingApproval', icon: Hand, pill: 'bg-orange-500/15 text-orange-300 ring-orange-400/50' },
  Completed: { label: 'Completed', icon: CheckCircle2, pill: 'bg-emerald-500/15 text-emerald-300 ring-emerald-400/40' },
  Failed: { label: 'Failed', icon: XCircle, pill: 'bg-rose-500/15 text-rose-300 ring-rose-400/40' },
  Skipped: { label: 'Skipped', icon: CircleSlash, pill: 'bg-slate-600/10 text-slate-500 ring-slate-600/30' },
};

export const WORKFLOW_STATUS_META: Record<WorkflowStatus, StatusMeta> = {
  Pending: { label: 'Kuyrukta', icon: Circle, pill: 'bg-slate-500/10 text-slate-300 ring-slate-500/30' },
  Planning: { label: 'Planlanıyor', icon: Loader2, pill: 'bg-sky-500/15 text-sky-300 ring-sky-400/40', spin: true },
  Running: { label: 'Çalışıyor', icon: Loader2, pill: 'bg-sky-500/15 text-sky-300 ring-sky-400/40', spin: true },
  AwaitingApproval: { label: 'Onay bekliyor', icon: Hand, pill: 'bg-orange-500/15 text-orange-300 ring-orange-400/50' },
  Synthesizing: {
    label: 'Sentezleniyor',
    icon: Loader2,
    pill: 'bg-violet-500/15 text-violet-300 ring-violet-400/40',
    spin: true,
  },
  Completed: { label: 'Tamamlandı', icon: CheckCircle2, pill: 'bg-emerald-500/15 text-emerald-300 ring-emerald-400/40' },
  Failed: { label: 'Başarısız', icon: XCircle, pill: 'bg-rose-500/15 text-rose-300 ring-rose-400/40' },
  Cancelled: { label: 'İptal edildi', icon: CircleSlash, pill: 'bg-slate-500/10 text-slate-400 ring-slate-500/30' },
};

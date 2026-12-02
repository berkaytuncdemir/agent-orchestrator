import { useCallback, useEffect, useMemo, useState } from 'react';
import { AlertTriangle, Loader2, Sparkles, Workflow } from 'lucide-react';
import { ApiError, api } from './api/client';
import type { HumanDecision, LlmProviderKind, LlmProviderStatus } from './api/types';
import { ApprovalModal } from './components/approval/ApprovalModal';
import { CanvasLegend } from './components/canvas/CanvasLegend';
import { WorkflowCanvas } from './components/canvas/WorkflowCanvas';
import { ToastStack } from './components/common/ToastStack';
import { StepInspector } from './components/inspector/StepInspector';
import { TopControlBar } from './components/layout/TopControlBar';
import { HistoryDrawer } from './components/layout/HistoryDrawer';
import { BottomDock } from './components/panels/BottomDock';
import { useToasts } from './hooks/useToasts';
import { useWorkflowHub } from './hooks/useWorkflowHub';
import { session, useSession } from './auth/session';
import { SessionIndicator } from './components/layout/SessionIndicator';

const HASH_PREFIX = '#/workflows/';
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

const EXAMPLE_GOALS = [
  'E-ticaret mikroservis mimarisi için veritabanı şemasını tasarla, güvenlik risklerini analiz et ve API uç noktalarını dokümante et',
  'Hastane randevu sistemi için veri modelini tasarla ve KVKK risklerini değerlendir',
  'Design the architecture of a real-time chat service and assess its scaling risks',
];

function readWorkflowIdFromHash(): string | null {
  const hash = window.location.hash;
  if (!hash.startsWith(HASH_PREFIX)) {
    return null;
  }
  const id = hash.slice(HASH_PREFIX.length);
  return GUID.test(id) ? id.toLowerCase() : null;
}

function errorMessage(error: unknown): string {
  if (error instanceof ApiError || error instanceof Error) {
    return error.message;
  }
  return 'Beklenmeyen bir hata oluştu.';
}

export default function App() {
  const [workflowId, setWorkflowId] = useState<string | null>(readWorkflowIdFromHash);
  const [selectedStepId, setSelectedStepId] = useState<string | null>(null);
  const [historyOpen, setHistoryOpen] = useState(false);
  const [deferredApprovalId, setDeferredApprovalId] = useState<string | null>(null);
  const [providers, setProviders] = useState<LlmProviderStatus[]>([]);
  const { toasts, push, dismiss } = useToasts();
  const auth = useSession();
  const authKey = auth.status === 'signed-in' && auth.user ? `${auth.user.id}|${auth.user.role}` : null;
  const hub = useWorkflowHub(workflowId, authKey);
  const { workflow, messages, trips } = hub.state;

  useEffect(() => {
    void session.initialize();
  }, []);

  // Mirrors the server rule: only the run's owner or an Admin may approve, revise, abort or cancel.
  const decisionLock = useMemo((): string | null => {
    const user = auth.user;
    if (!user) {
      return 'Karar vermek için oturum açın.';
    }
    if (!workflow || user.role === 'Admin' || workflow.createdBy === null || workflow.createdBy === user.id) {
      return null;
    }
    return `Bu iş akışı ${workflow.createdBy} kullanıcısına ait. Yalnızca sahibi veya bir Admin karar verebilir.`;
  }, [auth.user, workflow]);

  // Hash routing keeps the selected run across reloads and makes runs linkable.
  useEffect(() => {
    const onHashChange = (): void => {
      setWorkflowId(readWorkflowIdFromHash());
    };
    window.addEventListener('hashchange', onHashChange);
    return () => {
      window.removeEventListener('hashchange', onHashChange);
    };
  }, []);

  const selectWorkflow = useCallback((id: string) => {
    window.location.hash = `${HASH_PREFIX}${id}`;
    setWorkflowId(id);
  }, []);

  useEffect(() => {
    setSelectedStepId(null);
  }, [workflowId]);

  useEffect(() => {
    if (hub.status !== 'connected') {
      return;
    }
    const abort = new AbortController();
    api
      .listProviders(abort.signal)
      .then(setProviders)
      .catch((e: unknown) => {
        if (!abort.signal.aborted) {
          push('error', `Sağlayıcılar yüklenemedi: ${errorMessage(e)}`);
        }
      });
    return () => {
      abort.abort();
    };
  }, [hub.status, push]);

  // A pending approval blocks the whole run: every new checkpoint opens the approval dialog once.
  // Deferring hides it; the header status pill brings it back.
  const pendingApprovalStep = useMemo(() => {
    const id = workflow?.pendingApprovalStepId;
    const step = id ? workflow.steps.find((s) => s.id === id) : undefined;
    return step?.status === 'AwaitingApproval' ? step : null;
  }, [workflow]);
  const showApprovalModal = pendingApprovalStep !== null && deferredApprovalId !== pendingApprovalStep.id;

  const selectedStep = useMemo(
    () => (selectedStepId ? (workflow?.steps.find((s) => s.id === selectedStepId) ?? null) : null),
    [workflow, selectedStepId],
  );

  const startWorkflow = useCallback(
    async (goal: string, provider: LlmProviderKind): Promise<boolean> => {
      try {
        const created = await api.createWorkflow({ goal, provider });
        selectWorkflow(created.id);
        if (created.provider !== provider) {
          push('info', `${provider} için API anahtarı yok; iş akışı ${created.provider} sağlayıcısıyla başlatıldı.`);
        }
        return true;
      } catch (e) {
        push('error', errorMessage(e));
        return false;
      }
    },
    [push, selectWorkflow],
  );

  const cancelWorkflow = useCallback(async (): Promise<void> => {
    if (!workflowId) {
      return;
    }
    try {
      await api.cancelWorkflow(workflowId, 'Kullanıcı arayüzden iptal etti.');
      push('info', 'İptal isteği gönderildi.');
    } catch (e) {
      push('error', errorMessage(e));
    }
  }, [push, workflowId]);

  const submitDecision = useCallback(
    async (stepId: string, decision: HumanDecision, feedback?: string): Promise<boolean> => {
      if (!workflowId) {
        return false;
      }
      try {
        await api.submitApproval(workflowId, { stepId, decision, feedback });
        return true;
      } catch (e) {
        push('error', errorMessage(e));
        return false;
      }
    },
    [push, workflowId],
  );

  const closeInspector = useCallback(() => {
    setSelectedStepId(null);
  }, []);

  const closeHistory = useCallback(() => {
    setHistoryOpen(false);
  }, []);

  const deferApproval = useCallback(() => {
    setDeferredApprovalId(pendingApprovalStep?.id ?? null);
  }, [pendingApprovalStep]);

  const inspectFromApproval = useCallback((stepId: string) => {
    setDeferredApprovalId(stepId);
    setSelectedStepId(stepId);
  }, []);

  return (
    <div className="flex h-screen flex-col overflow-hidden bg-surface-950">
      <TopControlBar
        providers={providers}
        workflow={workflow}
        hubStatus={hub.status}
        syncing={hub.syncing}
        lastSyncedAt={hub.lastSyncedAt}
        historyOpen={historyOpen}
        onToggleHistory={() => {
          setHistoryOpen((open) => !open);
        }}
        onShowApproval={
          pendingApprovalStep
            ? () => {
                setDeferredApprovalId(null);
              }
            : undefined
        }
        onResync={hub.resync}
        onStart={startWorkflow}
        onCancel={cancelWorkflow}
        canStart={auth.status === 'signed-in'}
        steerLock={decisionLock}
        sessionSlot={<SessionIndicator />}
      />

      <div className="flex min-h-0 flex-1">
        <main className="relative flex min-w-0 flex-1">
          {workflow ? (
            <>
              <div className="flex min-w-0 flex-1 flex-col">
                <div className="relative min-h-0 flex-1">
                  <div className="pointer-events-none absolute inset-x-0 top-0 z-10 flex flex-col items-center gap-2 p-3">
                    <div
                      className="pointer-events-auto max-w-3xl truncate rounded-lg border border-surface-600 bg-surface-900/90 px-3 py-1.5 text-xs text-slate-400 backdrop-blur"
                      title={workflow.goal}
                    >
                      <span className="mr-1.5 font-semibold text-slate-300">Hedef:</span>
                      {workflow.goal}
                    </div>
                    {workflow.status === 'Failed' && workflow.failureReason && (
                      <div className="pointer-events-auto flex max-w-3xl items-start gap-2 rounded-lg border border-rose-500/40 bg-rose-950/80 px-3 py-2 text-xs text-rose-200">
                        <AlertTriangle className="mt-0.5 h-3.5 w-3.5 shrink-0" aria-hidden />
                        {workflow.failureReason}
                      </div>
                    )}
                  </div>
                  <WorkflowCanvas
                    workflow={workflow}
                    messages={messages}
                    trips={trips}
                    selectedStepId={selectedStepId}
                    onSelectStep={setSelectedStepId}
                  />
                  <CanvasLegend />
                </div>
                <BottomDock workflow={workflow} messages={messages} trips={trips} onSelectStep={setSelectedStepId} />
              </div>
              {selectedStep && (
                <StepInspector
                  workflow={workflow}
                  step={selectedStep}
                  messages={messages}
                  trip={trips[selectedStep.id] ?? null}
                  onClose={closeInspector}
                  onSelectStep={setSelectedStepId}
                  onDecision={submitDecision}
                  decisionLock={decisionLock}
                />
              )}
            </>
          ) : workflowId && hub.syncError ? (
            <div className="flex h-full flex-1 items-center justify-center p-8">
              <div className="max-w-md rounded-xl border border-rose-500/30 bg-rose-500/5 p-6 text-center">
                <AlertTriangle className="mx-auto h-8 w-8 text-rose-300" aria-hidden />
                <p className="mt-3 text-sm text-rose-200">{hub.syncError}</p>
                <button
                  type="button"
                  onClick={hub.resync}
                  className="mt-4 rounded-lg px-3 py-1.5 text-sm text-slate-200 ring-1 ring-inset ring-surface-600 hover:bg-surface-700"
                >
                  Tekrar dene
                </button>
              </div>
            </div>
          ) : workflowId ? (
            <div className="flex h-full flex-1 items-center justify-center gap-2 text-sm text-slate-500">
              <Loader2 className="h-4 w-4 animate-spin" aria-hidden />
              İş akışı yükleniyor…
            </div>
          ) : (
            <div className="flex h-full flex-1 items-center justify-center p-8">
              <div className="max-w-xl text-center">
                <span className="mx-auto flex h-14 w-14 items-center justify-center rounded-2xl bg-gradient-to-br from-sky-500/20 to-violet-500/20 ring-1 ring-inset ring-white/10">
                  <Workflow className="h-7 w-7 text-sky-200" aria-hidden />
                </span>
                <h1 className="mt-4 text-lg font-semibold text-slate-100">Bir hedef ver, ajanlar plan yapsın</h1>
                <p className="mt-2 text-sm text-slate-400">
                  Orchestrator hedefi görevlere böler; Researcher ve Architect çalışır, Critic her çıktıyı puanlar ve gerekirse
                  revizyon ister. Tüm akış bu kanvasta canlı izlenir.
                </p>
                <div className="mt-6 space-y-2">
                  {EXAMPLE_GOALS.map((goal) => (
                    <button
                      type="button"
                      key={goal}
                      onClick={() => void startWorkflow(goal, 'Mock')}
                      className="flex w-full items-center gap-2 rounded-lg border border-surface-600 bg-surface-900 px-3 py-2.5 text-left text-sm text-slate-300 hover:border-sky-500/50 hover:text-slate-100"
                    >
                      <Sparkles className="h-4 w-4 shrink-0 text-sky-300" aria-hidden />
                      {goal}
                    </button>
                  ))}
                </div>
              </div>
            </div>
          )}
        </main>
      </div>

      <HistoryDrawer
        open={historyOpen}
        selectedId={workflowId}
        version={hub.directoryVersion}
        onSelect={selectWorkflow}
        onClose={closeHistory}
      />

      {workflow && pendingApprovalStep && showApprovalModal && (
        <ApprovalModal
          key={pendingApprovalStep.id}
          step={pendingApprovalStep}
          steps={workflow.steps}
          messages={messages}
          onDecision={submitDecision}
          decisionLock={decisionLock}
          onDefer={deferApproval}
          onInspect={inspectFromApproval}
        />
      )}

      <ToastStack toasts={toasts} onDismiss={dismiss} />
    </div>
  );
}

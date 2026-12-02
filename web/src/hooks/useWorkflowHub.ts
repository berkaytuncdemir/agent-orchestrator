import { useCallback, useEffect, useReducer, useRef, useState } from 'react';
import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  HttpError,
  LogLevel,
  type IRetryPolicy,
  type RetryContext,
} from '@microsoft/signalr';
import { API_BASE_URL, ApiError, api, fetchMessagesSince } from '../api/client';
import { TERMINAL_WORKFLOW_STATUSES, type WorkflowEvent } from '../api/types';
import { session } from '../auth/session';
import { initialWorkflowState, workflowReducer, type WorkflowState } from '../state/workflowReducer';

export const HUB_PATH = '/hubs/workflows';

export type HubStatus = 'connecting' | 'connected' | 'reconnecting' | 'disconnected';

export interface WorkflowHub {
  status: HubStatus;
  state: WorkflowState;
  /** True while a REST snapshot / catch-up fetch is in flight. */
  syncing: boolean;
  syncError: string | null;
  lastSyncedAt: number | null;
  /** Bumped whenever any workflow is created or changes status; drives the run list refresh. */
  directoryVersion: number;
  /** Re-fetches the snapshot and every message after the last applied sequence. */
  resync: () => void;
}

const RETRY_DELAYS_MS = [0, 1_000, 2_000, 5_000, 10_000, 15_000, 30_000];
const DIRECTORY_EVENTS = new Set<WorkflowEvent['type']>(['workflow.created', 'workflow.status_changed']);
const DEDUPE_WINDOW = 256;

const isUnauthorized = (error: unknown): boolean => error instanceof HttpError && error.statusCode === 401;

/** Retries forever with capped exponential steps and jitter, so the dashboard never gives up. */
const foreverRetryPolicy: IRetryPolicy = {
  nextRetryDelayInMilliseconds(context: RetryContext): number {
    if (isUnauthorized(context.retryReason)) {
      // The next attempt's accessTokenFactory waits for this renewal.
      void session.renewAfterUnauthorized();
    }
    const index = Math.min(context.previousRetryCount, RETRY_DELAYS_MS.length - 1);
    const base = RETRY_DELAYS_MS[index] ?? 30_000;
    return base + Math.floor(Math.random() * 500);
  },
};

function describe(error: unknown): string {
  if (error instanceof ApiError) {
    return error.message;
  }
  return error instanceof Error ? error.message : 'Bilinmeyen hata';
}

/**
 * Live view of one workflow over SignalR (`/hubs/workflows`).
 *
 * - `authKey` identifies the signed-in user; the hub only connects while it is set and reconnects
 *   with a fresh access token whenever it changes. The token travels as `access_token`, because
 *   browsers cannot add headers to WebSocket requests.
 * - The connection reconnects automatically and indefinitely; an initial start failure is retried too.
 * - On every (re)connect the client re-joins its groups (group membership is per connection) and
 *   catches up over REST: the workflow snapshot plus `/messages?afterSequence=<last applied>`.
 * - Events that arrive while a snapshot is in flight are buffered and replayed on top of it.
 * - Lifecycle and approval events are delivered through both the workflow and the "all" group, so
 *   events are de-duplicated by content.
 */
export function useWorkflowHub(workflowId: string | null, authKey: string | null): WorkflowHub {
  const [state, dispatch] = useReducer(workflowReducer, initialWorkflowState);
  const [status, setStatus] = useState<HubStatus>('connecting');
  const [syncing, setSyncing] = useState(false);
  const [syncError, setSyncError] = useState<string | null>(null);
  const [lastSyncedAt, setLastSyncedAt] = useState<number | null>(null);
  const [directoryVersion, setDirectoryVersion] = useState(0);

  const connectionRef = useRef<HubConnection | null>(null);
  const selectedRef = useRef<string | null>(workflowId);
  const subscribedRef = useRef<string | null>(null);
  const lastSequenceRef = useRef(0);
  const syncGenerationRef = useRef(0);
  const syncAbortRef = useRef<AbortController | null>(null);
  const bufferRef = useRef<WorkflowEvent[] | null>(null);
  const recentEventsRef = useRef<string[]>([]);

  useEffect(() => {
    lastSequenceRef.current = state.lastSequence;
  }, [state.lastSequence]);

  const sync = useCallback(async (mode: 'full' | 'catch-up') => {
    const id = selectedRef.current;
    if (!id) {
      return;
    }

    const generation = ++syncGenerationRef.current;
    syncAbortRef.current?.abort();
    const abort = new AbortController();
    syncAbortRef.current = abort;
    bufferRef.current = [];
    setSyncing(true);

    try {
      const afterSequence = mode === 'full' ? 0 : lastSequenceRef.current;
      const [workflow, messages] = await Promise.all([
        api.getWorkflow(id, abort.signal),
        fetchMessagesSince(id, afterSequence, abort.signal),
      ]);
      if (generation !== syncGenerationRef.current) {
        return;
      }

      dispatch({ type: 'snapshot', workflow, messages });
      const buffered = bufferRef.current;
      bufferRef.current = null;
      for (const event of buffered) {
        dispatch({ type: 'event', event, replay: true });
      }
      setSyncError(null);
      setLastSyncedAt(Date.now());
    } catch (error) {
      if (generation !== syncGenerationRef.current || abort.signal.aborted) {
        return;
      }
      bufferRef.current = null;
      setSyncError(describe(error));
    } finally {
      if (generation === syncGenerationRef.current) {
        setSyncing(false);
      }
    }
  }, []);

  const joinGroups = useCallback(
    async (connection: HubConnection) => {
      await connection.invoke('SubscribeToAll');
      const id = selectedRef.current;
      if (id) {
        await connection.invoke('SubscribeToWorkflow', id);
      }
      subscribedRef.current = id;
      setDirectoryVersion((v) => v + 1);
      await sync('catch-up');
    },
    [sync],
  );

  // Connection lifecycle: one connection per signed-in user; StrictMode's double effect is safe.
  useEffect(() => {
    if (!authKey) {
      setStatus('disconnected');
      return;
    }
    // Read through a function so TypeScript does not narrow the flag across awaits.
    const lifecycle = { disposed: false };
    const isDisposed = (): boolean => lifecycle.disposed;
    let restartTimer: ReturnType<typeof setTimeout> | undefined;
    let attempt = 0;

    const connection = new HubConnectionBuilder()
      .withUrl(`${API_BASE_URL}${HUB_PATH}`, {
        accessTokenFactory: async () => (await session.getAccessToken()) ?? '',
      })
      .withAutomaticReconnect(foreverRetryPolicy)
      .configureLogging(import.meta.env.DEV ? LogLevel.Warning : LogLevel.Error)
      .build();
    connection.serverTimeoutInMilliseconds = 30_000;
    connection.keepAliveIntervalInMilliseconds = 10_000;
    connectionRef.current = connection;

    connection.on('WorkflowEvent', (event: WorkflowEvent) => {
      const key = JSON.stringify(event);
      const recent = recentEventsRef.current;
      if (recent.includes(key)) {
        return;
      }
      recent.push(key);
      if (recent.length > DEDUPE_WINDOW) {
        recent.shift();
      }

      if (DIRECTORY_EVENTS.has(event.type)) {
        setDirectoryVersion((v) => v + 1);
      }
      if (event.workflowRunId !== selectedRef.current) {
        return;
      }
      if (bufferRef.current) {
        bufferRef.current.push(event);
        return;
      }

      dispatch({ type: 'event', event, replay: false });
      // Terminal transitions carry fields (final report, failure reason, totals) best taken from
      // the authoritative snapshot.
      if (event.type === 'workflow.status_changed' && TERMINAL_WORKFLOW_STATUSES.includes(event.to)) {
        void sync('catch-up');
      }
    });

    connection.onreconnecting(() => {
      if (!isDisposed()) {
        setStatus('reconnecting');
      }
    });

    connection.onreconnected(() => {
      if (isDisposed()) {
        return;
      }
      setStatus('connected');
      joinGroups(connection).catch((error: unknown) => {
        setSyncError(describe(error));
      });
    });

    // Tracks the in-flight start so disposal can wait for it: stopping a connection in the middle
    // of negotiation (React StrictMode mounts effects twice in development) logs a spurious error.
    let pendingStart: Promise<void> | null = null;

    const start = async (): Promise<void> => {
      if (isDisposed()) {
        return;
      }
      setStatus(attempt === 0 ? 'connecting' : 'reconnecting');
      try {
        pendingStart = connection.start();
        await pendingStart;
        if (isDisposed()) {
          return;
        }
        attempt = 0;
        setStatus('connected');
        await joinGroups(connection);
      } catch (error) {
        if (isDisposed() || connection.state === HubConnectionState.Connected) {
          setSyncError(describe(error));
          return;
        }
        if (isUnauthorized(error)) {
          await session.renewAfterUnauthorized();
        }
        const delay = RETRY_DELAYS_MS[Math.min(attempt, RETRY_DELAYS_MS.length - 1)] ?? 30_000;
        attempt += 1;
        setStatus('disconnected');
        restartTimer = setTimeout(() => void start(), Math.max(delay, 1_000));
      }
    };

    // Automatic reconnect only covers drops of an established connection; a final close (e.g.
    // the server rejected the reconnect) restarts the connection from scratch.
    connection.onclose(() => {
      if (isDisposed()) {
        return;
      }
      setStatus('disconnected');
      restartTimer = setTimeout(() => void start(), 2_000);
    });

    void start();

    return () => {
      lifecycle.disposed = true;
      clearTimeout(restartTimer);
      syncAbortRef.current?.abort();
      connectionRef.current = null;
      const stop = (): void => {
        void connection.stop();
      };
      if (pendingStart) {
        pendingStart.then(stop, stop);
      } else {
        stop();
      }
    };
  }, [authKey, joinGroups, sync]);

  // Selection: move the workflow-group subscription and load a fresh snapshot.
  useEffect(() => {
    const previous = subscribedRef.current;
    selectedRef.current = workflowId;
    lastSequenceRef.current = 0;
    dispatch({ type: 'select', workflowId });
    setSyncError(null);

    const connection = connectionRef.current;
    const switchGroups = async (): Promise<void> => {
      if (connection?.state === HubConnectionState.Connected) {
        if (previous && previous !== workflowId) {
          await connection.invoke('UnsubscribeFromWorkflow', previous);
        }
        if (workflowId) {
          await connection.invoke('SubscribeToWorkflow', workflowId);
        }
        subscribedRef.current = workflowId;
      }
    };

    if (!workflowId) {
      syncAbortRef.current?.abort();
      bufferRef.current = null;
      setSyncing(false);
    }

    switchGroups()
      .catch((error: unknown) => {
        setSyncError(describe(error));
      })
      .finally(() => {
        if (workflowId && selectedRef.current === workflowId) {
          void sync('full');
        }
      });
  }, [workflowId, sync]);

  const resync = useCallback(() => {
    void sync('catch-up');
  }, [sync]);

  return { status, state, syncing, syncError, lastSyncedAt, directoryVersion, resync };
}

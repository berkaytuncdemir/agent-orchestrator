import { useSyncExternalStore } from 'react';
import { API_BASE_URL } from '../api/config';

export type Role = 'Admin' | 'Operator';

export interface AuthUser {
  id: string;
  name: string;
  role: Role;
  /** `demo`, `jwt` or `api_key`. */
  authMethod: string;
}

export interface SessionState {
  status: 'loading' | 'signed-in' | 'signed-out';
  user: AuthUser | null;
  /** Epoch milliseconds, or null when the token carries no expiry. */
  expiresAt: number | null;
  demoEnabled: boolean;
  /** Set while the API is unreachable or after a failed sign-in. */
  error: string | null;
}

interface StoredSession {
  token: string;
  expiresAt: number | null;
  user: AuthUser;
}

interface TokenResponse {
  accessToken: string;
  tokenType: string;
  expiresAtUtc: string;
  user: AuthUser;
}

const STORAGE_KEY = 'agent-orchestrator.session';
/** Renew this long before expiry so requests never race the deadline. */
const REFRESH_MARGIN_MS = 60_000;
const INIT_RETRY_MS = [1_000, 2_000, 5_000, 10_000];

let state: SessionState = { status: 'loading', user: null, expiresAt: null, demoEnabled: false, error: null };
let token: string | null = null;
let renewal: Promise<string | null> | null = null;
let initialized = false;
const listeners = new Set<() => void>();

function update(patch: Partial<SessionState>): void {
  state = { ...state, ...patch };
  for (const listener of listeners) {
    listener();
  }
}

function persist(stored: StoredSession | null): void {
  try {
    if (stored) {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(stored));
    } else {
      localStorage.removeItem(STORAGE_KEY);
    }
  } catch {
    // Private mode or blocked storage: the session simply lasts until the tab closes.
  }
}

function readStored(): StoredSession | null {
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    return raw ? (JSON.parse(raw) as StoredSession) : null;
  } catch {
    return null;
  }
}

function isFresh(expiresAt: number | null): boolean {
  return expiresAt === null || expiresAt - Date.now() > REFRESH_MARGIN_MS;
}

/** Reads `exp` from a JWT payload without verifying it (the server verifies). */
function jwtExpiry(raw: string): number | null {
  try {
    const payload = raw.split('.')[1];
    if (!payload) {
      return null;
    }
    const json = atob(payload.replace(/-/g, '+').replace(/_/g, '/'));
    const exp = (JSON.parse(json) as { exp?: unknown }).exp;
    return typeof exp === 'number' ? exp * 1000 : null;
  } catch {
    return null;
  }
}

function adopt(next: StoredSession): void {
  token = next.token;
  persist(next);
  update({ status: 'signed-in', user: next.user, expiresAt: next.expiresAt, error: null });
}

function clear(error: string | null = null): void {
  token = null;
  persist(null);
  update({ status: 'signed-out', user: null, expiresAt: null, error });
}

async function fetchJson(path: string, init: RequestInit = {}): Promise<{ status: number; body: unknown }> {
  const response = await fetch(`${API_BASE_URL}${path}`, init);
  const body: unknown = response.headers.get('Content-Type')?.includes('json') ? await response.json() : null;
  return { status: response.status, body };
}

async function whoAmI(candidate: string): Promise<AuthUser | null> {
  const { status, body } = await fetchJson('/api/auth/me', { headers: { Authorization: `Bearer ${candidate}` } });
  return status === 200 && body ? (body as AuthUser) : null;
}

async function requestDemoToken(role: Role, name?: string): Promise<StoredSession> {
  const { status, body: raw } = await fetchJson('/api/auth/demo-token', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
    body: JSON.stringify({ role, name: name ?? null }),
  });
  const body = raw as TokenResponse | null;
  if (status !== 200 || !body) {
    throw new Error(
      status === 404
        ? 'Demo oturumları bu sunucuda kapalı.'
        : status === 429
          ? 'Çok fazla oturum isteği; biraz bekleyin.'
          : `Demo oturumu açılamadı (HTTP ${String(status)}).`,
    );
  }
  return { token: body.accessToken, expiresAt: Date.parse(body.expiresAtUtc), user: body.user };
}

function demoHandle(user: AuthUser | null): string | undefined {
  return user?.authMethod === 'demo' ? user.name : undefined;
}

/**
 * Client-side session: holds the access token, renews demo sessions before they expire or after
 * a 401, and exposes the signed-in user to React through `useSession`.
 */
export const session = {
  subscribe: (listener: () => void): (() => void) => {
    listeners.add(listener);
    return () => {
      listeners.delete(listener);
    };
  },

  getSnapshot: (): SessionState => state,

  /** Loads the auth configuration, restores a stored session and signs in a demo operator automatically. */
  async initialize(): Promise<void> {
    if (initialized) {
      return;
    }
    initialized = true;

    for (let attempt = 0; ; attempt++) {
      try {
        const { status, body: raw } = await fetchJson('/api/auth/config');
        const body = raw as { demoTokensEnabled: boolean } | null;
        if (status !== 200 || !body) {
          throw new Error(`HTTP ${String(status)}`);
        }
        update({ demoEnabled: body.demoTokensEnabled, error: null });
        break;
      } catch {
        update({ error: 'API sunucusuna ulaşılamıyor; yeniden deneniyor…' });
        const delay = INIT_RETRY_MS[Math.min(attempt, INIT_RETRY_MS.length - 1)] ?? 10_000;
        await new Promise((resolve) => setTimeout(resolve, delay));
      }
    }

    const stored = readStored();
    if (stored && isFresh(stored.expiresAt)) {
      const user = await whoAmI(stored.token).catch(() => null);
      if (user) {
        adopt({ ...stored, user });
        return;
      }
    }

    if (state.demoEnabled) {
      await session.signInDemo(stored?.user.role ?? 'Operator', demoHandle(stored?.user ?? null)).catch((error: unknown) => {
        clear(error instanceof Error ? error.message : 'Demo oturumu açılamadı.');
      });
      return;
    }
    clear();
  },

  async signInDemo(role: Role, name?: string): Promise<void> {
    adopt(await requestDemoToken(role, name));
  },

  /** Signs in with a token issued elsewhere (identity provider, CLI). */
  async signInWithToken(raw: string): Promise<void> {
    const candidate = raw.trim().replace(/^Bearer\s+/i, '');
    const user = await whoAmI(candidate);
    if (!user) {
      throw new Error('Token geçersiz veya süresi dolmuş.');
    }
    adopt({ token: candidate, expiresAt: jwtExpiry(candidate), user });
  },

  signOut(): void {
    clear();
  },

  /** A usable access token: renews an expiring demo session; null when signed out. */
  async getAccessToken(): Promise<string | null> {
    if (renewal) {
      return renewal;
    }
    if (token && isFresh(state.expiresAt)) {
      return token;
    }
    return token ? session.renewAfterUnauthorized() : null;
  },

  /**
   * Called after a 401 (expired token, rotated server key). Demo sessions are renewed silently
   * with the same role; other sessions are signed out. Concurrent callers share one renewal.
   */
  renewAfterUnauthorized(): Promise<string | null> {
    renewal ??= (async () => {
      const user = state.user;
      if (state.demoEnabled && user?.authMethod === 'demo') {
        try {
          adopt(await requestDemoToken(user.role, user.name));
          return token;
        } catch (error) {
          clear(error instanceof Error ? error.message : 'Oturum yenilenemedi.');
          return null;
        }
      }
      clear(user ? 'Oturumunuzun süresi doldu. Lütfen yeniden oturum açın.' : null);
      return null;
    })().finally(() => {
      renewal = null;
    });
    return renewal;
  },
};

export function useSession(): SessionState {
  return useSyncExternalStore(session.subscribe, session.getSnapshot);
}

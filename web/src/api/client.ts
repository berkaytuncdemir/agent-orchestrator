import type {
  AgentMessage,
  CreateWorkflowRequest,
  LlmProviderStatus,
  PagedResult,
  ProblemDetails,
  SubmitApprovalRequest,
  WorkflowDetail,
  WorkflowStatus,
  WorkflowSummary,
} from './types';

import { session } from '../auth/session';
import { API_BASE_URL } from './config';

export { API_BASE_URL };

/** Error raised for any non-2xx response; carries the server's ProblemDetails when present. */
export class ApiError extends Error {
  readonly status: number;
  readonly problem: ProblemDetails | null;

  constructor(status: number, problem: ProblemDetails | null, fallback: string, retryAfterSeconds?: number) {
    super(ApiError.localize(status, retryAfterSeconds) ?? ApiError.describe(problem) ?? fallback);
    this.name = 'ApiError';
    this.status = status;
    this.problem = problem;
  }

  /** Turkish messages for the security responses the UI must explain. */
  private static localize(status: number, retryAfterSeconds?: number): string | null {
    switch (status) {
      case 401:
        return 'Oturumunuzun süresi doldu. Lütfen yeniden oturum açın.';
      case 403:
        return 'Bu işlem için yetkiniz yok. Yalnızca iş akışının sahibi veya bir Admin karar verebilir; API anahtarlarını yalnızca Admin değiştirebilir.';
      case 429:
        return retryAfterSeconds
          ? `Çok fazla istek gönderildi. ${String(retryAfterSeconds)} sn sonra tekrar deneyin.`
          : 'Çok fazla istek gönderildi. Biraz sonra tekrar deneyin.';
      default:
        return null;
    }
  }

  private static describe(problem: ProblemDetails | null): string | null {
    if (!problem) {
      return null;
    }
    const fieldErrors = problem.errors ? Object.values(problem.errors).flat() : [];
    if (fieldErrors.length > 0) {
      return fieldErrors.join(' ');
    }
    return problem.detail ?? problem.title ?? null;
  }
}

async function request<T>(path: string, init: RequestInit = {}, signal?: AbortSignal, isRetry = false): Promise<T> {
  const headers = new Headers(init.headers);
  headers.set('Accept', 'application/json');
  if (init.body !== undefined) {
    headers.set('Content-Type', 'application/json');
  }
  const token = await session.getAccessToken();
  if (token) {
    headers.set('Authorization', `Bearer ${token}`);
  }

  let response: Response;
  try {
    response = await fetch(`${API_BASE_URL}${path}`, { ...init, headers, signal });
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') {
      throw error;
    }
    throw new ApiError(0, null, 'API sunucusuna ulaşılamadı. Backend çalışıyor mu?');
  }

  if (response.status === 401 && !isRetry) {
    // The token expired or the server rotated its key: renew once (demo sessions) and replay.
    if (await session.renewAfterUnauthorized()) {
      return request<T>(path, init, signal, true);
    }
  }

  if (!response.ok) {
    let problem: ProblemDetails | null = null;
    const contentType = response.headers.get('Content-Type') ?? '';
    if (contentType.includes('json')) {
      problem = (await response.json().catch(() => null)) as ProblemDetails | null;
    }
    const retryAfter = Number.parseInt(response.headers.get('Retry-After') ?? '', 10);
    throw new ApiError(
      response.status,
      problem,
      `İstek başarısız oldu (HTTP ${String(response.status)}).`,
      Number.isFinite(retryAfter) ? retryAfter : undefined,
    );
  }

  if (response.status === 202 || response.status === 204) {
    return undefined as T;
  }
  return (await response.json()) as T;
}

const json = (body: unknown): string => JSON.stringify(body);

export const api = {
  listWorkflows(page = 1, pageSize = 20, status?: WorkflowStatus, signal?: AbortSignal): Promise<PagedResult<WorkflowSummary>> {
    const statusQuery = status ? `&status=${status}` : '';
    return request(`/api/workflows?page=${page}&pageSize=${pageSize}${statusQuery}`, {}, signal);
  },

  getWorkflow(id: string, signal?: AbortSignal): Promise<WorkflowDetail> {
    return request(`/api/workflows/${id}`, {}, signal);
  },

  getMessages(id: string, afterSequence: number, limit = 500, signal?: AbortSignal): Promise<AgentMessage[]> {
    return request(`/api/workflows/${id}/messages?afterSequence=${afterSequence}&limit=${limit}`, {}, signal);
  },

  createWorkflow(body: CreateWorkflowRequest): Promise<WorkflowDetail> {
    return request('/api/workflows', { method: 'POST', body: json(body) });
  },

  submitApproval(id: string, body: SubmitApprovalRequest): Promise<void> {
    return request(`/api/workflows/${id}/approvals`, { method: 'POST', body: json(body) });
  },

  cancelWorkflow(id: string, reason?: string): Promise<void> {
    return request(`/api/workflows/${id}/cancel`, { method: 'POST', body: json({ reason: reason ?? null }) });
  },

  listProviders(signal?: AbortSignal): Promise<LlmProviderStatus[]> {
    return request('/api/providers', {}, signal);
  },
};

/** Pages through `/messages` until the server returns a short page. */
export async function fetchMessagesSince(id: string, afterSequence: number, signal?: AbortSignal): Promise<AgentMessage[]> {
  const pageSize = 500;
  const all: AgentMessage[] = [];
  let cursor = afterSequence;
  for (;;) {
    const page = await api.getMessages(id, cursor, pageSize, signal);
    all.push(...page);
    const last = page.at(-1);
    if (page.length < pageSize || !last) {
      return all;
    }
    cursor = last.sequence;
  }
}

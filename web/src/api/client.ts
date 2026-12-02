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

/** Origin of the API. Empty means same origin (Vite proxy in development, reverse proxy in production). */
export const API_BASE_URL = (import.meta.env.VITE_API_BASE_URL ?? '').replace(/\/+$/, '');

/** Error raised for any non-2xx response; carries the server's ProblemDetails when present. */
export class ApiError extends Error {
  readonly status: number;
  readonly problem: ProblemDetails | null;

  constructor(status: number, problem: ProblemDetails | null, fallback: string) {
    super(ApiError.describe(problem) ?? fallback);
    this.name = 'ApiError';
    this.status = status;
    this.problem = problem;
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

async function request<T>(path: string, init: RequestInit = {}, signal?: AbortSignal): Promise<T> {
  const headers = new Headers(init.headers);
  headers.set('Accept', 'application/json');
  if (init.body !== undefined) {
    headers.set('Content-Type', 'application/json');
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

  if (!response.ok) {
    let problem: ProblemDetails | null = null;
    const contentType = response.headers.get('Content-Type') ?? '';
    if (contentType.includes('json')) {
      problem = (await response.json().catch(() => null)) as ProblemDetails | null;
    }
    throw new ApiError(response.status, problem, `İstek başarısız oldu (HTTP ${response.status}).`);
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

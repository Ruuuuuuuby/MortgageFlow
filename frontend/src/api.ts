import axios, { AxiosError } from 'axios';
import type { Attempt, Audit, IntegrationJob, Loan, LoanStats, Mapping, OutboxMessage, OutboxStats, PageResult, SimulatorLoan, SimulatorResponse, ValidationInput, ValidationResult } from './types';

export const api = axios.create({ baseURL: import.meta.env.VITE_API_BASE_URL || '/api', timeout: 12000, headers: { Accept: 'application/json' } });
export type AppApiError = { status?: number; title: string; detail?: string; correlationId?: string; fields?: Record<string, string[]>; cancelled?: boolean };
export function mapApiError(error: unknown): AppApiError {
  if (axios.isCancel(error)) return { title: 'Request cancelled', cancelled: true };
  if (error instanceof AxiosError) {
    const body = error.response?.data as { title?: string; detail?: string; errors?: Record<string, string[]> } | undefined;
    const status = error.response?.status;
    const title = body?.title || ({ 400: 'Check the submitted values', 404: 'Record not found', 409: 'Record changed', 429: 'Too many requests', 502: 'Downstream service unavailable', 503: 'Service unavailable' }[status ?? 0] || (error.response ? `Request failed (${status})` : 'Network request failed'));
    return { status, title, detail: body?.detail || error.message, correlationId: error.response?.headers['x-correlation-id'], fields: body?.errors };
  }
  return { title: 'Unexpected error', detail: error instanceof Error ? error.message : 'Please try again.' };
}
export const get = async <T>(path: string, params?: Record<string, unknown>, signal?: AbortSignal) => (await api.get<T>(path, { params, signal })).data;
export const post = async <T>(path: string, data?: unknown, headers?: Record<string, string>, signal?: AbortSignal) => (await api.post<T>(path, data, { headers, signal })).data;
export const put = async <T>(path: string, data: unknown, signal?: AbortSignal) => (await api.put<T>(path, data, { signal })).data;
export const remove = async (path: string, signal?: AbortSignal) => api.delete(path, { signal });

export const apiCalls = {
  loans: (params: { search?: string; statusId?: number; page: number; pageSize: number }, signal?: AbortSignal) => get<PageResult<Loan>>('/loans', params, signal),
  loan: (id: number, signal?: AbortSignal) => get<Loan>(`/loans/${id}`, undefined, signal),
  stats: (signal?: AbortSignal) => get<LoanStats>('/loans/statistics', undefined, signal),
  audit: (id: number, signal?: AbortSignal) => get<Audit[]>(`/loans/${id}/audit`, undefined, signal),
  createLoan: (value: unknown) => post<Loan>('/loans', value),
  updateLoan: (id: number, value: unknown) => put<Loan>(`/loans/${id}`, value),
  deleteLoan: (id: number) => remove(`/loans/${id}`),
  validateLoan: (id: number, value: ValidationInput, signal?: AbortSignal) => post<ValidationResult>(`/loans/${id}/validate`, value, undefined, signal),
  jobs: (params: { status?: string; loanId?: number; page: number; pageSize: number }, signal?: AbortSignal) => get<PageResult<IntegrationJob>>('/integrations/jobs', params, signal),
  job: (id: number, signal?: AbortSignal) => get<IntegrationJob>(`/integrations/jobs/${id}`, undefined, signal),
  attempts: (id: number, signal?: AbortSignal) => get<Attempt[]>(`/integrations/jobs/${id}/attempts`, undefined, signal),
  retryJob: (id: number) => post<IntegrationJob>(`/integrations/jobs/${id}/retry`),
  mapping: (id: number, signal?: AbortSignal) => get<Mapping>(`/integrations/mappings/${id}`, undefined, signal),
  integrationStats: (signal?: AbortSignal) => get<{ pending: number; processing: number; retryScheduled: number; succeeded: number; deadLettered: number; total: number }>('/integrations/statistics', undefined, signal),
  sync: (id: number, idempotencyKey: string) => post<IntegrationJob>(`/integrations/loans/${id}/sync`, undefined, { 'Idempotency-Key': idempotencyKey }),
  outbox: (params: { status?: string; page: number; pageSize: number }, signal?: AbortSignal) => get<PageResult<OutboxMessage>>('/outbox/messages', params, signal),
  outboxStats: (signal?: AbortSignal) => get<OutboxStats>('/outbox/statistics', undefined, signal),
  outboxMessage: (id: number, signal?: AbortSignal) => get<OutboxMessage>(`/outbox/messages/${id}`, undefined, signal),
  retryOutbox: (id: number) => post<OutboxMessage>(`/outbox/messages/${id}/retry`),
  fieldChange: (loan: SimulatorLoan, fieldName: string, value: unknown, signal?: AbortSignal) => post<SimulatorResponse>('/simulator/field-change', { loan, fieldName, value }, undefined, signal),
  beforeCommit: (loan: SimulatorLoan, signal?: AbortSignal) => post<SimulatorResponse>('/simulator/before-commit', { loan }, undefined, signal),
  health: (signal?: AbortSignal) => api.get('/health/ready', { signal }).then(r => r.status === 200),
  serviceHealth: (signal?: AbortSignal) => get<Array<{ name: string; status: string; detail?: string }>>('/health/services', undefined, signal),
};

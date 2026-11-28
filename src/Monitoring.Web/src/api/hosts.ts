import { apiRequest } from './client';
import type { CreateHostResponse, EnrollmentCodeResponse, HostDetail, HostSummary } from './types';

export const listHosts = (archivedOrSignal?: boolean | AbortSignal, signal?: AbortSignal) => {
  const archived = typeof archivedOrSignal === 'boolean' ? archivedOrSignal : false;
  const sig = archivedOrSignal instanceof AbortSignal ? archivedOrSignal : signal;
  return apiRequest<HostSummary[]>(`/api/hosts${archived ? '?archived=true' : ''}`, { signal: sig });
};

export const getHost = (id: string, includeArchived = false, signal?: AbortSignal) =>
  apiRequest<HostDetail>(`/api/hosts/${encodeURIComponent(id)}${includeArchived ? '?includeArchived=true' : ''}`, { signal });

/** Development endpoint (decision A36). The returned code is shown once and never stored. */
export const createHost = (displayName: string) =>
  apiRequest<CreateHostResponse>('/api/hosts', { method: 'POST', body: { displayName } });

export const issueEnrollmentCode = (id: string) =>
  apiRequest<EnrollmentCodeResponse>(`/api/hosts/${encodeURIComponent(id)}/enrollment-codes`, { method: 'POST' });

export const archiveHost = (id: string) =>
  apiRequest<void>(`/api/hosts/${encodeURIComponent(id)}/archive`, { method: 'POST' });

export const revokeHost = (id: string) =>
  apiRequest<void>(`/api/hosts/${encodeURIComponent(id)}/revoke`, { method: 'POST' });

export const unarchiveHost = (id: string) =>
  apiRequest<void>(`/api/hosts/${encodeURIComponent(id)}/unarchive`, { method: 'POST' });

export const deleteHost = (id: string, confirmationName: string) =>
  apiRequest<void>(`/api/hosts/${encodeURIComponent(id)}`, {
    method: 'DELETE',
    body: { confirmationName },
  });

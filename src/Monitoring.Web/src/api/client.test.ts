import { afterEach, describe, expect, it, vi } from 'vitest';
import { apiRequest } from './client';
import { ApiError } from './errors';

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('apiRequest', () => {
  it('returns the parsed body and uses the same origin credentials', async () => {
    const fetchMock = vi.fn().mockResolvedValue(json([{ id: '1' }]));
    vi.stubGlobal('fetch', fetchMock);

    const result = await apiRequest<{ id: string }[]>('/api/hosts');

    expect(result).toEqual([{ id: '1' }]);
    expect(fetchMock).toHaveBeenCalledWith(
      '/api/hosts',
      expect.objectContaining({ method: 'GET', credentials: 'same-origin' }),
    );
  });

  it('sends a JSON body on POST', async () => {
    const fetchMock = vi.fn().mockResolvedValue(json({}, 201));
    vi.stubGlobal('fetch', fetchMock);

    await apiRequest('/api/hosts', { method: 'POST', body: { displayName: 'web' } });

    const init = fetchMock.mock.calls[0][1] as RequestInit;
    expect(init.body).toBe('{"displayName":"web"}');
    expect(init.headers).toMatchObject({ 'Content-Type': 'application/json' });
  });

  it('parses ProblemDetails into an ApiError with status and code', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn().mockResolvedValue(json({ title: 'host_not_found', detail: 'No such host.', code: 'host_not_found' }, 404)),
    );

    const error = await apiRequest('/api/hosts/x').catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect(error).toMatchObject({ status: 404, code: 'host_not_found', message: 'No such host.', isNotFound: true });
  });

  it('falls back to the status when the body is not JSON', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response('boom', { status: 502 })));

    const error = await apiRequest('/api/hosts').catch((e: unknown) => e);

    expect(error).toMatchObject({ status: 502, code: 'http_502' });
  });

  it('maps a failed request to a network error', async () => {
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('Failed to fetch')));

    const error = await apiRequest('/api/hosts').catch((e: unknown) => e);

    expect(error).toMatchObject({ status: 0, code: 'network_error' });
  });
});

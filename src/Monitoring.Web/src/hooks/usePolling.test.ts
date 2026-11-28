import { act, renderHook } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { usePolling } from './usePolling';

function setVisibility(state: 'visible' | 'hidden') {
  Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => state });
  document.dispatchEvent(new Event('visibilitychange'));
}

beforeEach(() => {
  vi.useFakeTimers();
  setVisibility('visible');
});

afterEach(() => {
  vi.useRealTimers();
});

describe('usePolling', () => {
  it('loads at once and then on every interval', async () => {
    const load = vi.fn().mockResolvedValue('ok');
    const { result } = renderHook(() => usePolling(load, 1000));

    await act(async () => {});
    expect(result.current.data).toBe('ok');
    expect(result.current.loading).toBe(false);
    expect(load).toHaveBeenCalledTimes(1);

    await act(async () => {
      await vi.advanceTimersByTimeAsync(2000);
    });
    expect(load).toHaveBeenCalledTimes(3);
  });

  it('stops polling while the tab is hidden and refreshes when it is visible again', async () => {
    const load = vi.fn().mockResolvedValue('ok');
    renderHook(() => usePolling(load, 1000));
    await act(async () => {});
    expect(load).toHaveBeenCalledTimes(1);

    act(() => setVisibility('hidden'));
    await act(async () => {
      await vi.advanceTimersByTimeAsync(5000);
    });
    expect(load).toHaveBeenCalledTimes(1);

    await act(async () => setVisibility('visible'));
    expect(load).toHaveBeenCalledTimes(2);
  });

  it('exposes an error and retries on reload', async () => {
    const load = vi.fn().mockRejectedValueOnce(new Error('x')).mockResolvedValue('ok');
    const { result } = renderHook(() => usePolling(load, 1000));
    await act(async () => {});
    expect(result.current.error).toBeDefined();

    await act(async () => result.current.reload());
    expect(result.current.data).toBe('ok');
    expect(result.current.error).toBeUndefined();
  });
});

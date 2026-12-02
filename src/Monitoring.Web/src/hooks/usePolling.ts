import { useCallback, useEffect, useRef, useState } from 'react';
import { ApiError } from '../api/errors';

export const POLL_INTERVAL_MS = 15_000;

export interface PollingState<T> {
  data: T | undefined;
  error: ApiError | undefined;
  loading: boolean;
  reload: () => void;
}

/**
 * Runs `load` immediately and then every `intervalMs` while the tab is visible.
 * A hidden tab pauses polling, and becoming visible again refreshes at once.
 * A new `load` identity (for example a changed host or period) starts over with the loading state.
 */
export function usePolling<T>(
  load: (signal: AbortSignal) => Promise<T>,
  intervalMs: number = POLL_INTERVAL_MS,
): PollingState<T> {
  const [data, setData] = useState<T>();
  const [error, setError] = useState<ApiError>();
  const [loading, setLoading] = useState(true);
  const [reloadToken, setReloadToken] = useState(0);
  const loadRef = useRef(load);

  useEffect(() => {
    loadRef.current = load;
  });

  useEffect(() => {
    let timer: ReturnType<typeof setInterval> | undefined;
    let controller: AbortController | undefined;
    let cancelled = false;

    const run = async () => {
      controller?.abort();
      controller = new AbortController();
      const signal = controller.signal;
      try {
        const result = await loadRef.current(signal);
        if (!cancelled && !signal.aborted) {
          setData(result);
          setError(undefined);
        }
      } catch (e) {
        if (!cancelled && !signal.aborted) {
          setError(e instanceof ApiError ? e : new ApiError(0, 'unknown_error', 'Unexpected error.'));
        }
      } finally {
        if (!cancelled && !signal.aborted) {
          setLoading(false);
        }
      }
    };

    const start = () => {
      if (timer === undefined) {
        timer = setInterval(() => void run(), intervalMs);
      }
    };
    const stop = () => {
      if (timer !== undefined) {
        clearInterval(timer);
        timer = undefined;
      }
    };
    const onVisibility = () => {
      if (document.visibilityState === 'visible') {
        void run();
        start();
      } else {
        stop();
      }
    };

    setLoading(true);
    void run();
    if (document.visibilityState === 'visible') {
      start();
    }
    document.addEventListener('visibilitychange', onVisibility);

    return () => {
      cancelled = true;
      controller?.abort();
      stop();
      document.removeEventListener('visibilitychange', onVisibility);
    };
  }, [load, intervalMs, reloadToken]);

  const reload = useCallback(() => setReloadToken((token) => token + 1), []);
  return { data, error, loading, reload };
}

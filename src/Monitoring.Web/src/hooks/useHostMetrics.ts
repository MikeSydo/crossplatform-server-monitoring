import { useCallback } from 'react';
import { getHost } from '../api/hosts';
import { getLatestMetrics, getMetricSeries } from '../api/metrics';
import type { HostDetail, LatestMetric, MetricSeries } from '../api/types';
import { rangeBounds, type TimeRange } from '../utils/time';
import { usePolling, type PollingState } from './usePolling';

export interface HostMetrics {
  host: HostDetail;
  latest: LatestMetric[];
  series: MetricSeries[];
  /** The window the series were requested for; the chart axes span exactly this window. */
  from: Date;
  to: Date;
  /** The period the window belongs to; it changes together with the data, not before it. */
  range: TimeRange;
}

/** Loads the host, its latest values, and one series per kind and instance for the period ending now. */
export function useHostMetrics(hostId: string, range: TimeRange): PollingState<HostMetrics> {
  const load = useCallback(
    async (signal: AbortSignal): Promise<HostMetrics> => {
      const [host, latest] = await Promise.all([getHost(hostId, true, signal), getLatestMetrics(hostId, signal)]);
      const { from, to } = rangeBounds(range);
      const series = await Promise.all(
        latest.map((metric) =>
          getMetricSeries(hostId, { kind: metric.kind, instance: metric.instance, from, to }, signal),
        ),
      );
      return { host, latest, series, from, to, range };
    },
    [hostId, range],
  );

  return usePolling(load);
}

import { apiRequest } from './client';
import type { LatestMetric, MetricKindCode, MetricSeries } from './types';

export interface SeriesQuery {
  kind: MetricKindCode;
  instance: string;
  from: Date;
  to: Date;
  maxPoints?: number;
}

export const getLatestMetrics = (hostId: string, signal?: AbortSignal) =>
  apiRequest<LatestMetric[]>(`/api/hosts/${encodeURIComponent(hostId)}/metrics/latest`, { signal });

export function getMetricSeries(hostId: string, query: SeriesQuery, signal?: AbortSignal) {
  const params = new URLSearchParams({
    instance: query.instance,
    from: query.from.toISOString(),
    to: query.to.toISOString(),
    maxPoints: String(query.maxPoints ?? 500),
  });
  return apiRequest<MetricSeries>(
    `/api/hosts/${encodeURIComponent(hostId)}/metrics/${query.kind}?${params.toString()}`,
    { signal },
  );
}

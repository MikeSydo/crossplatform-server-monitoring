import type { LatestMetric } from '../api/types';

const metricTitles: Record<string, string> = {
  'cpu.usage': 'CPU',
  'mem.used': 'Memory',
  'disk.used': 'Disk',
  'net.rx': 'Network in',
  'net.tx': 'Network out',
};

export const metricTitle = (kind: string, instance: string) =>
  `${metricTitles[kind] ?? kind}${instance ? ` (${instance})` : ''}`;

export function formatValue(value: number, unit: LatestMetric['unit']): string {
  if (unit === 'percent') {
    return `${value.toFixed(1)} %`;
  }

  const units = ['B/s', 'KB/s', 'MB/s', 'GB/s'];
  let scaled = value;
  let index = 0;
  while (scaled >= 1024 && index < units.length - 1) {
    scaled /= 1024;
    index++;
  }
  return `${index === 0 ? Math.round(scaled) : scaled.toFixed(1)} ${units[index]}`;
}

export function formatDateTime(iso: string | null): string {
  return iso ? new Date(iso).toLocaleString() : 'never';
}

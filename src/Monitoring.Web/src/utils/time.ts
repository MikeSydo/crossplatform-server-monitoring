export interface TimeRange {
  id: string;
  label: string;
  shortLabel: string;
  minutes: number;
}

export const timeRanges: readonly TimeRange[] = [
  { id: '15m', label: '15 minutes', shortLabel: '15 min', minutes: 15 },
  { id: '1h', label: '1 hour', shortLabel: '1 h', minutes: 60 },
  { id: '6h', label: '6 hours', shortLabel: '6 h', minutes: 360 },
  { id: '24h', label: '24 hours', shortLabel: '24 h', minutes: 1440 },
  { id: '7d', label: '7 days', shortLabel: '7 d', minutes: 10080 },
];

export const defaultTimeRange = timeRanges[1];

export function rangeBounds(range: TimeRange, now: Date = new Date()): { from: Date; to: Date } {
  return { from: new Date(now.getTime() - range.minutes * 60_000), to: now };
}

export function formatRelativeTime(date: Date | string | null): string {
  if (!date) return 'never';
  const d = typeof date === 'string' ? new Date(date) : date;
  if (isNaN(d.getTime())) return 'never';
  const diffSec = Math.max(0, Math.floor((Date.now() - d.getTime()) / 1000));
  if (diffSec < 60) return `${diffSec} s ago`;
  const diffMin = Math.floor(diffSec / 60);
  if (diffMin < 60) return `${diffMin} min ago`;
  const diffH = Math.floor(diffMin / 60);
  if (diffH < 24) return `${diffH} h ago`;
  const diffD = Math.floor(diffH / 24);
  return `${diffD} d ago`;
}

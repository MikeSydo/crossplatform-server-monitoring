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

/** Local midnights inside the window, oldest first. For 7 days ending now: today and the 6 previous days. */
export function dayTicks(from: Date, to: Date): Date[] {
  const ticks: Date[] = [];
  const day = new Date(from.getFullYear(), from.getMonth(), from.getDate());
  if (day < from) day.setDate(day.getDate() + 1);
  for (; day <= to; day.setDate(day.getDate() + 1)) {
    ticks.push(new Date(day));
  }
  return ticks;
}

const pad = (value: number) => String(value).padStart(2, '0');

const dayMonth = (date: Date) => `${pad(date.getDate())}.${pad(date.getMonth() + 1)}`;

const hourMinute = (date: Date) => `${pad(date.getHours())}:${pad(date.getMinutes())}`;

/** Label of an x axis tick: dates for periods of several days, times otherwise. */
export function axisLabel(date: Date, range: TimeRange): string {
  return range.minutes > 1440 ? dayMonth(date) : hourMinute(date);
}

/** Full local date and time for the chart tooltip. */
export function tooltipLabel(date: Date): string {
  return `${dayMonth(date)} ${hourMinute(date)}:${pad(date.getSeconds())}`;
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

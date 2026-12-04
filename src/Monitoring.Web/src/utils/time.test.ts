import { describe, expect, it } from 'vitest';
import { axisLabel, dayTicks, rangeBounds, timeRanges, tooltipLabel } from './time';

const range = (id: string) => timeRanges.find((r) => r.id === id)!;

describe('rangeBounds', () => {
  it('ends now and spans the period', () => {
    const now = new Date(2026, 11, 4, 1, 1);
    const { from, to } = rangeBounds(range('1h'), now);

    expect(to).toEqual(now);
    expect(from).toEqual(new Date(2026, 11, 4, 0, 1));
  });
});

describe('dayTicks', () => {
  it('gives today and the 6 previous days for a 7-day window', () => {
    const now = new Date(2026, 11, 4, 13, 30);
    const { from, to } = rangeBounds(range('7d'), now);

    const ticks = dayTicks(from, to);

    expect(ticks.map((d) => d.getDate())).toEqual([28, 29, 30, 1, 2, 3, 4]);
    expect(ticks.every((d) => d.getHours() === 0 && d.getMinutes() === 0)).toBe(true);
  });

  it('includes the start when it is exactly midnight', () => {
    const ticks = dayTicks(new Date(2026, 11, 1), new Date(2026, 11, 2, 12));

    expect(ticks).toEqual([new Date(2026, 11, 1), new Date(2026, 11, 2)]);
  });
});

describe('axisLabel', () => {
  const noon = new Date(2026, 11, 4, 12, 5);
  const midnight = new Date(2026, 11, 4);

  it('shows the time for periods up to a day', () => {
    expect(axisLabel(noon, range('15m'))).toBe('12:05');
    expect(axisLabel(noon, range('24h'))).toBe('12:05');
  });

  it('shows the time, not the date, at midnight in the 24-hour period', () => {
    expect(axisLabel(midnight, range('24h'))).toBe('00:00');
  });

  it('shows the date for the 7-day period', () => {
    expect(axisLabel(noon, range('7d'))).toBe('04.12');
  });
});

describe('tooltipLabel', () => {
  it('shows the date and the time to the second', () => {
    expect(tooltipLabel(new Date(2026, 11, 4, 9, 3, 7))).toBe('04.12 09:03:07');
  });
});

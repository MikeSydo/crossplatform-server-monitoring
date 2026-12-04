import { Card, CardContent, Typography, useColorScheme } from '@mui/material';
import { LineChart } from '@mui/x-charts/LineChart';
import type { MetricSeries } from '../api/types';
import { tokens } from '../tokens';
import { formatValue, metricTitle } from '../utils/format';
import { axisLabel, dayTicks, tooltipLabel, type TimeRange } from '../utils/time';

interface MetricChartProps {
  series: MetricSeries;
  /** The requested window: the x axis always spans it, also where there is no data. */
  from: Date;
  to: Date;
  range: TimeRange;
}

/** One line per series. Points with a null value are gaps, and the line is not connected across them. */
export function MetricChart({ series, from, to, range }: MetricChartProps) {
  const { mode } = useColorScheme();
  const t = mode === 'dark' ? tokens.dark : tokens.light;
  const isTx = series.kind === 'net.tx';
  const lineColor = isTx ? t.tx : t.rx;
  const hasData = series.points.some((p) => p.value !== null);

  return (
    <Card variant="outlined" sx={{ height: '100%' }}>
      <CardContent sx={{ p: 2, '&:last-child': { pb: 2 } }}>
        <Typography
          variant="subtitle1"
          sx={{
            fontWeight: 600,
            fontSize: 14,
            lineHeight: '20px',
            color: 'text.primary',
            mb: 1.5,
          }}
        >
          {metricTitle(series.kind, series.instance)}
        </Typography>

        {hasData ? (
          <LineChart
            height={220}
            xAxis={[
              {
                scaleType: 'time',
                data: series.points.map((p) => new Date(p.ts)),
                min: from,
                max: to,
                tickInterval: range.minutes > 1440 ? dayTicks(from, to) : 'auto',
                valueFormatter: (value: Date, context) =>
                  context.location === 'tick' ? axisLabel(value, range) : tooltipLabel(value),
                tickLabelStyle: { fontSize: 11, fill: t.text2 },
              },
            ]}
            yAxis={
              series.unit === 'percent'
                ? [{ min: 0, max: 100, tickLabelStyle: { fontSize: 11, fill: t.text2 } }]
                : [{ min: 0, tickLabelStyle: { fontSize: 11, fill: t.text2 } }]
            }
            series={[
              {
                data: series.points.map((p) => p.value),
                color: lineColor,
                curve: 'linear',
                showMark: false,
                connectNulls: false,
                valueFormatter: (value) => (value === null ? '' : formatValue(value, series.unit)),
              },
            ]}
            grid={{ horizontal: true }}
            margin={{ top: 12, bottom: 24, left: 45, right: 12 }}
            skipAnimation
            hideLegend
          />
        ) : (
          <Typography color="text.secondary" sx={{ py: 6, textAlign: 'center', fontSize: 13 }}>
            No data for this period.
          </Typography>
        )}
      </CardContent>
    </Card>
  );
}

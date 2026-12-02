import { Card, CardContent, LinearProgress, Typography, Box } from '@mui/material';
import type { LatestMetric } from '../api/types';
import { formatValue, metricTitle } from '../utils/format';
import { formatRelativeTime } from '../utils/time';

export function CurrentValueCard({ metric }: { metric: LatestMetric }) {
  const isPercent = metric.unit === 'percent';
  const displayVal = formatValue(metric.value, metric.unit);

  return (
    <Card variant="outlined" sx={{ height: '100%', display: 'flex', flexDirection: 'column' }}>
      <CardContent sx={{ p: 2, '&:last-child': { pb: 2 } }}>
        <Typography
          variant="caption"
          component="div"
          sx={{
            fontWeight: 600,
            fontSize: 12,
            letterSpacing: '0.04em',
            textTransform: 'uppercase',
            color: 'text.secondary',
            mb: 0.75,
          }}
        >
          {metricTitle(metric.kind, metric.instance)}
        </Typography>

        <Typography
          component="div"
          sx={{
            fontFamily: '"IBM Plex Mono", monospace',
            fontSize: 24,
            lineHeight: '30px',
            fontWeight: 500,
            color: 'text.primary',
            mb: 0.5,
          }}
        >
          {displayVal}
        </Typography>

        {isPercent && (
          <Box sx={{ my: 1 }}>
            <LinearProgress
              variant="determinate"
              value={Math.min(100, Math.max(0, metric.value))}
              sx={{
                height: 6,
                borderRadius: 3,
                bgcolor: 'action.hover',
                '& .MuiLinearProgress-bar': {
                  borderRadius: 3,
                },
              }}
            />
          </Box>
        )}

        <Typography variant="caption" component="div" sx={{ color: 'text.secondary', fontSize: 12, mt: 0.5 }}>
          Updated {formatRelativeTime(new Date(metric.ts))}
        </Typography>
      </CardContent>
    </Card>
  );
}

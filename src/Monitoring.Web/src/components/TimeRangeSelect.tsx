import { ToggleButton, ToggleButtonGroup } from '@mui/material';
import { timeRanges, type TimeRange } from '../utils/time';

interface TimeRangeSelectProps {
  value: TimeRange;
  onChange: (range: TimeRange) => void;
}

export function TimeRangeSelect({ value, onChange }: TimeRangeSelectProps) {
  return (
    <ToggleButtonGroup
      exclusive
      size="small"
      value={value.id}
      aria-label="Time range"
      onChange={(_, id: string | null) => {
        const next = timeRanges.find((range) => range.id === id);
        if (next) {
          onChange(next);
        }
      }}
      sx={{
        bgcolor: 'background.paper',
        '& .MuiToggleButton-root': {
          height: 32,
          px: 1.5,
          fontSize: 13,
          fontWeight: 500,
          textTransform: 'none',
          borderColor: 'divider',
          '&.Mui-selected': {
            bgcolor: 'action.selected',
            color: 'primary.main',
            fontWeight: 600,
            '&:hover': {
              bgcolor: 'action.selected',
            },
          },
        },
      }}
    >
      {timeRanges.map((range) => (
        <ToggleButton key={range.id} value={range.id} aria-label={range.label}>
          {range.shortLabel}
        </ToggleButton>
      ))}
    </ToggleButtonGroup>
  );
}

import { Box, useColorScheme } from '@mui/material';
import type { HostStatus } from '../api/types';
import { tokens } from '../tokens';

interface StatusChipProps {
  status: HostStatus | string;
}

export function StatusChip({ status }: StatusChipProps) {
  const { mode } = useColorScheme();
  const t = mode === 'dark' ? tokens.dark : tokens.light;

  let tone: { fg: string; bg: string; bd: string };
  let icon: React.ReactNode;
  const label = status;

  switch (status) {
    case 'Online':
      tone = { fg: t.okFg, bg: t.okBg, bd: t.okBd };
      icon = (
        <svg width="8" height="8" viewBox="0 0 8 8" aria-hidden="true" style={{ flexShrink: 0 }}>
          <circle cx="4" cy="4" r="4" fill="currentColor" />
        </svg>
      );
      break;
    case 'Offline':
      tone = { fg: t.errFg, bg: t.errBg, bd: t.errBd };
      icon = (
        <svg width="8" height="8" viewBox="0 0 8 8" aria-hidden="true" style={{ flexShrink: 0 }}>
          <circle cx="4" cy="4" r="3.1" fill="none" stroke="currentColor" strokeWidth="1.6" />
        </svg>
      );
      break;
    case 'Pending':
      tone = { fg: t.warnFg, bg: t.warnBg, bd: t.warnBd };
      icon = (
        <svg
          width="12"
          height="12"
          viewBox="0 0 24 24"
          fill="none"
          stroke="currentColor"
          strokeWidth="2.2"
          strokeLinecap="round"
          strokeLinejoin="round"
          aria-hidden="true"
          style={{ flexShrink: 0 }}
        >
          <path d="M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0-18zM12 7.5V12l3 2" />
        </svg>
      );
      break;
    case 'Revoked':
      tone = { fg: t.neuFg, bg: t.neuBg, bd: t.neuBd };
      icon = (
        <svg
          width="12"
          height="12"
          viewBox="0 0 24 24"
          fill="none"
          stroke="currentColor"
          strokeWidth="2.2"
          strokeLinecap="round"
          strokeLinejoin="round"
          aria-hidden="true"
          style={{ flexShrink: 0 }}
        >
          <path d="M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0-18zM5.7 5.7l12.6 12.6" />
        </svg>
      );
      break;
    case 'Archived':
      tone = { fg: t.neuFg, bg: t.neuBg, bd: t.neuBd };
      icon = (
        <svg
          width="12"
          height="12"
          viewBox="0 0 24 24"
          fill="none"
          stroke="currentColor"
          strokeWidth="2.2"
          strokeLinecap="round"
          strokeLinejoin="round"
          aria-hidden="true"
          style={{ flexShrink: 0 }}
        >
          <path d="M3.5 4.5h17v4h-17zM5.5 8.5v11h13v-11M10 12.5h4" />
        </svg>
      );
      break;
    default:
      tone = { fg: t.neuFg, bg: t.neuBg, bd: t.neuBd };
      icon = null;
  }

  return (
    <Box
      component="span"
      sx={{
        display: 'inline-flex',
        alignItems: 'center',
        gap: '6px',
        height: 22,
        padding: '0 8px',
        borderRadius: '4px',
        border: '1px solid',
        borderColor: tone.bd,
        bgcolor: tone.bg,
        color: tone.fg,
        fontSize: 12,
        fontWeight: 500,
        lineHeight: 1,
        whiteSpace: 'nowrap',
        boxSizing: 'border-box',
        verticalAlign: 'middle',
      }}
    >
      {icon}
      <span>{label}</span>
    </Box>
  );
}

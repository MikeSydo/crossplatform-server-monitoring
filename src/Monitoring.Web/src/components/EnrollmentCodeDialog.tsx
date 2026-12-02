import { Alert, Button, Dialog, DialogActions, DialogContent, DialogTitle, Stack, Typography } from '@mui/material';
import { useState } from 'react';
import type { EnrollmentCodeResponse } from '../api/types';

interface EnrollmentCodeDialogProps {
  /** The one-time code lives only in this prop. The parent drops it when the dialog closes. */
  enrollment: EnrollmentCodeResponse | null;
  title?: string;
  onClose: () => void;
}

function CopyBlock({ label, value }: { label: string; value: string }) {
  const [copied, setCopied] = useState(false);

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(value);
      setCopied(true);
    } catch {
      setCopied(false);
    }
  };

  return (
    <Stack spacing={0.5}>
      <Typography variant="caption" color="text.secondary">
        {label}
      </Typography>
      <Stack direction="row" spacing={1} alignItems="center">
        <Typography component="code" sx={{ fontFamily: 'monospace', wordBreak: 'break-all', flex: 1 }}>
          {value}
        </Typography>
        <Button size="small" onClick={() => void copy()} aria-label={`Copy ${label}`}>
          {copied ? 'Copied' : 'Copy'}
        </Button>
      </Stack>
    </Stack>
  );
}

export function EnrollmentCodeDialog({ enrollment, title = 'Host created', onClose }: EnrollmentCodeDialogProps) {
  const command = enrollment
    ? `agent enroll --server ${window.location.origin} --code ${enrollment.enrollmentCode}`
    : '';

  return (
    <Dialog open={enrollment !== null} onClose={onClose} fullWidth maxWidth="sm">
      <DialogTitle>{title}</DialogTitle>
      <DialogContent>
        <Alert severity="warning" sx={{ mb: 2 }}>
          This code is shown only once. Copy it now.
        </Alert>
        {enrollment && (
          <Stack spacing={2}>
            <CopyBlock label="Enrollment code" value={enrollment.enrollmentCode} />
            <CopyBlock label="Agent command" value={command} />
            <Typography variant="body2" color="text.secondary">
              The code expires at {new Date(enrollment.expiresAt).toLocaleTimeString()}.
            </Typography>
          </Stack>
        )}
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose} variant="contained">
          Done
        </Button>
      </DialogActions>
    </Dialog>
  );
}

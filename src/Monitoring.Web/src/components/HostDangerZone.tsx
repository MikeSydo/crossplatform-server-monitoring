import {
  Box,
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  Divider,
  Paper,
  Stack,
  TextField,
  Typography,
} from '@mui/material';
import { useState } from 'react';
import type { HostStatus } from '../api/types';

interface HostDangerZoneProps {
  hostName: string;
  hostStatus: HostStatus;
  loading: boolean;
  onArchive: () => void;
  onRevoke: () => void;
  onDelete: (confirmationName: string) => void;
}

type DangerAction = 'archive' | 'revoke' | 'delete';

const actionDetails: Record<DangerAction, { title: string; description: string; confirmation: string }> = {
  archive: {
    title: 'Archive host',
    description: 'Stop monitoring this host and preserve its historical telemetry.',
    confirmation: 'The host will be archived and its active agent token revoked. Historical telemetry will be preserved.',
  },
  revoke: {
    title: 'Revoke agent token',
    description: 'Disconnect the agent from this host. You can enroll it again later.',
    confirmation: 'The active agent token will be revoked and the host will stop accepting telemetry.',
  },
  delete: {
    title: 'Delete host permanently',
    description: 'Permanently delete this host, its credentials, and all historical telemetry.',
    confirmation: 'This permanently deletes the host, its credentials, and all historical telemetry. This cannot be undone.',
  },
};

const confirmLabels: Record<DangerAction, string> = {
  archive: 'I understand, archive this host',
  revoke: 'Revoke agent token',
  delete: 'Delete host permanently',
};

interface ActionRowProps {
  action: DangerAction;
  loading: boolean;
  onClick: (action: DangerAction) => void;
}

function ActionRow({ action, loading, onClick }: ActionRowProps) {
  const details = actionDetails[action];

  return (
    <Box
      sx={{
        display: 'flex',
        flexDirection: { xs: 'column', sm: 'row' },
        alignItems: { sm: 'center' },
        justifyContent: 'space-between',
        gap: 2,
        py: 2,
      }}
    >
      <Box>
        <Typography variant="subtitle1" component="h3" sx={{ fontWeight: 600 }}>
          {details.title}
        </Typography>
        <Typography variant="body2" color="text.secondary">
          {details.description}
        </Typography>
      </Box>
      <Button
        variant="outlined"
        color="error"
        onClick={() => onClick(action)}
        disabled={loading}
        sx={{ flexShrink: 0, alignSelf: { xs: 'flex-start', sm: 'center' } }}
      >
        {details.title}
      </Button>
    </Box>
  );
}

export function HostDangerZone({
  hostName,
  hostStatus,
  loading,
  onArchive,
  onRevoke,
  onDelete,
}: HostDangerZoneProps) {
  const [selectedAction, setSelectedAction] = useState<DangerAction | null>(null);
  const [confirmationName, setConfirmationName] = useState('');
  const confirmed = confirmationName === hostName;

  const openConfirmation = (action: DangerAction) => {
    setConfirmationName('');
    setSelectedAction(action);
  };

  const closeConfirmation = () => {
    if (loading) return;
    setSelectedAction(null);
    setConfirmationName('');
  };

  const confirmAction = () => {
    if (!selectedAction || !confirmed || loading) return;

    switch (selectedAction) {
      case 'archive':
        onArchive();
        break;
      case 'revoke':
        onRevoke();
        break;
      case 'delete':
        onDelete(confirmationName);
        break;
    }

    setSelectedAction(null);
    setConfirmationName('');
  };

  return (
    <Paper
      component="section"
      aria-labelledby="host-danger-zone-title"
      variant="outlined"
      sx={{ p: 2, mt: 3, borderColor: 'error.main' }}
    >
      <Typography id="host-danger-zone-title" variant="h2" component="h2" color="error.main">
        Danger zone
      </Typography>
      <Stack divider={<Divider flexItem />} sx={{ mt: 1 }}>
        {hostStatus !== 'Archived' && (
          <ActionRow action="archive" loading={loading} onClick={openConfirmation} />
        )}
        {(hostStatus === 'Online' || hostStatus === 'Offline') && (
          <ActionRow action="revoke" loading={loading} onClick={openConfirmation} />
        )}
        <ActionRow action="delete" loading={loading} onClick={openConfirmation} />
      </Stack>

      <Dialog
        open={selectedAction !== null}
        onClose={closeConfirmation}
        fullWidth
        maxWidth="sm"
      >
        {selectedAction && (
          <>
            <DialogTitle>{actionDetails[selectedAction].title}?</DialogTitle>
            <DialogContent>
              <DialogContentText sx={{ mb: 2 }}>
                {actionDetails[selectedAction].confirmation}
              </DialogContentText>
              <DialogContentText sx={{ mb: 1 }}>
                Type <strong>{hostName}</strong> to confirm.
              </DialogContentText>
              <TextField
                autoFocus
                fullWidth
                size="small"
                label="Type the host name to confirm"
                value={confirmationName}
                onChange={(event) => setConfirmationName(event.target.value)}
                disabled={loading}
                autoComplete="off"
              />
            </DialogContent>
            <DialogActions sx={{ px: 3, pb: 2 }}>
              <Button onClick={closeConfirmation} disabled={loading}>
                Cancel
              </Button>
              <Button
                variant="contained"
                color="error"
                onClick={confirmAction}
                disabled={!confirmed || loading}
              >
                {confirmLabels[selectedAction]}
              </Button>
            </DialogActions>
          </>
        )}
      </Dialog>
    </Paper>
  );
}

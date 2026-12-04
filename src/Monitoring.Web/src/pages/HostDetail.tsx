import {
  Alert,
  Box,
  Breadcrumbs,
  Button,
  Link as MuiLink,
  Paper,
  Stack,
  Typography,
} from '@mui/material';
import { Grid } from '@mui/material';
import { useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { archiveHost, deleteHost, issueEnrollmentCode, revokeHost, unarchiveHost } from '../api/hosts';
import type { EnrollmentCodeResponse } from '../api/types';
import { EnrollmentCodeDialog } from '../components/EnrollmentCodeDialog';
import { CurrentValueCard } from '../components/CurrentValueCard';
import { HostDangerZone } from '../components/HostDangerZone';
import { MetricChart } from '../components/MetricChart';
import { StatusChip } from '../components/StatusChip';
import { TimeRangeSelect } from '../components/TimeRangeSelect';
import { EmptyState } from '../components/states/EmptyState';
import { ErrorState } from '../components/states/ErrorState';
import { LoadingState } from '../components/states/LoadingState';
import { useHostMetrics } from '../hooks/useHostMetrics';
import { defaultTimeRange, formatRelativeTime } from '../utils/time';
import { NotFound } from './NotFound';

export function HostDetail() {
  const { id = '' } = useParams();
  const navigate = useNavigate();
  const [range, setRange] = useState(defaultTimeRange);
  const { data, error, loading, reload } = useHostMetrics(id, range);

  const [actionLoading, setActionLoading] = useState(false);
  const [actionError, setActionError] = useState<string | null>(null);
  const [enrollment, setEnrollment] = useState<EnrollmentCodeResponse | null>(null);

  if (error?.isNotFound) {
    return <NotFound />;
  }
  if (!data) {
    return error ? <ErrorState message={error.message} onRetry={reload} /> : loading ? <LoadingState /> : null;
  }

  const { host, latest, series, from, to } = data;
  const isOffline = host.status === 'Offline';
  const isPending = host.status === 'Pending';
  const isArchived = host.status === 'Archived';
  const canEnroll = isPending || host.status === 'Revoked';

  const osString = [host.osFamily, host.osVersion].filter(Boolean).join(' · ') || '—';
  const enrolledString = host.enrolledAt ? new Date(host.enrolledAt).toLocaleDateString() : '—';
  const lastSeenString = host.lastSeenAt ? `${formatRelativeTime(host.lastSeenAt)}` : 'never';

  const handleEnrollClick = async () => {
    if (!canEnroll || actionLoading) return;

    setActionLoading(true);
    setActionError(null);
    try {
      setEnrollment(await issueEnrollmentCode(host.id));
    } catch (err) {
      setActionError(err instanceof Error ? err.message : 'Failed to issue enrollment code.');
    } finally {
      setActionLoading(false);
    }
  };

  const handleRestoreClick = async () => {
    setActionLoading(true);
    setActionError(null);
    try {
      await unarchiveHost(host.id);
      reload();
    } catch (err) {
      setActionError(err instanceof Error ? err.message : 'Failed to restore host.');
      setActionLoading(false);
    }
  };

  const performArchive = async () => {
    setActionLoading(true);
    setActionError(null);
    try {
      await archiveHost(host.id);
      navigate('/');
    } catch (err) {
      setActionError(err instanceof Error ? err.message : 'Failed to archive host.');
      setActionLoading(false);
    }
  };

  const performRevoke = async () => {
    setActionLoading(true);
    setActionError(null);
    try {
      await revokeHost(host.id);
      navigate('/');
    } catch (err) {
      setActionError(err instanceof Error ? err.message : 'Failed to revoke agent token.');
      setActionLoading(false);
    }
  };

  const performDelete = async (confirmationName: string) => {
    setActionLoading(true);
    setActionError(null);
    try {
      await deleteHost(host.id, confirmationName);
      navigate('/');
    } catch (err) {
      setActionError(err instanceof Error ? err.message : 'Failed to delete host.');
      setActionLoading(false);
    }
  };

  return (
    <Box sx={{ maxWidth: 1200, mx: 'auto' }}>
      <Breadcrumbs sx={{ mb: 1.5 }}>
        <MuiLink component={Link} to={isArchived ? '/archived' : '/'} underline="hover" color="inherit" sx={{ fontSize: 13 }}>
          {isArchived ? 'Archived hosts' : 'Hosts'}
        </MuiLink>
        <Typography color="text.primary" sx={{ fontSize: 13, fontWeight: 500 }}>
          {host.displayName}
        </Typography>
      </Breadcrumbs>

      <Stack
        direction={{ xs: 'column', sm: 'row' }}
        justifyContent="space-between"
        alignItems={{ xs: 'flex-start', sm: 'center' }}
        gap={1.5}
        sx={{ mb: 2 }}
      >
        <Stack direction="row" spacing={1.5} alignItems="center">
          <Typography variant="h1" component="h1">
            {host.displayName}
          </Typography>
          <StatusChip status={host.status} />
        </Stack>

        <Stack direction="row" spacing={1}>
          <Button
            variant="contained"
            size="small"
            onClick={() => void handleEnrollClick()}
            disabled={!canEnroll || actionLoading}
          >
            Enroll
          </Button>
          {isArchived && (
            <Button
              variant="contained"
              color="primary"
              size="small"
              onClick={handleRestoreClick}
              disabled={actionLoading}
              startIcon={
                <svg
                  width="16"
                  height="16"
                  viewBox="0 0 24 24"
                  fill="none"
                  stroke="currentColor"
                  strokeWidth="2"
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  aria-hidden="true"
                >
                  <path d="M3 10h10a5 5 0 0 1 5 5v2" />
                  <path d="M3 10l6-6M3 10l6 6" />
                </svg>
              }
            >
              Restore host
            </Button>
          )}
        </Stack>
      </Stack>

      {actionError && (
        <Alert severity="error" sx={{ mb: 2 }} onClose={() => setActionError(null)}>
          {actionError}
        </Alert>
      )}

      {isArchived && (
        <Alert severity="info" sx={{ mb: 3 }}>
          This host is archived. Historical telemetry is preserved. Click &quot;Restore host&quot; to return it to monitoring.
        </Alert>
      )}

      <Paper
        variant="outlined"
        sx={{
          p: 2,
          mb: 3,
          bgcolor: 'background.paper',
          display: 'grid',
          gridTemplateColumns: { xs: 'repeat(2, 1fr)', sm: 'repeat(3, 1fr)', md: 'repeat(5, 1fr)' },
          gap: 2,
        }}
      >
        <Box>
          <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mb: 0.25 }}>
            Operating system
          </Typography>
          <Typography variant="body2" sx={{ fontWeight: 500 }}>
            {osString}
          </Typography>
        </Box>

        <Box>
          <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mb: 0.25 }}>
            Hostname
          </Typography>
          <Typography variant="body2" sx={{ fontFamily: '"IBM Plex Mono", monospace' }}>
            {host.hostname || '—'}
          </Typography>
        </Box>

        <Box>
          <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mb: 0.25 }}>
            Last seen
          </Typography>
          <Typography variant="body2">
            {lastSeenString}
          </Typography>
        </Box>

        <Box>
          <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mb: 0.25 }}>
            Agent version
          </Typography>
          <Typography variant="body2" sx={{ fontFamily: '"IBM Plex Mono", monospace' }}>
            {host.agentVersion || '—'}
          </Typography>
        </Box>

        <Box>
          <Typography variant="caption" color="text.secondary" sx={{ display: 'block', mb: 0.25 }}>
            Enrolled
          </Typography>
          <Typography variant="body2">
            {enrolledString}
          </Typography>
        </Box>
      </Paper>

      {isOffline && (
        <Alert severity="warning" sx={{ mb: 3 }}>
          Host is offline. The charts and metrics below reflect the last received batch.
        </Alert>
      )}

      {isPending && (
        <Alert severity="info" sx={{ mb: 3 }}>
          Waiting for the agent to complete enrollment and submit its first metrics batch.
        </Alert>
      )}

      {error && <ErrorState message={error.message} onRetry={reload} />}

      {latest.length === 0 ? (
        <EmptyState title="No metrics yet">
          <Typography color="text.secondary">Data appears after the agent sends its first batch.</Typography>
        </EmptyState>
      ) : (
        <>
          <Grid container spacing={2} sx={{ mb: 3 }}>
            {latest.map((metric) => (
              <Grid key={`${metric.kind}|${metric.instance}`} size={{ xs: 12, sm: 6, md: 3 }}>
                <CurrentValueCard metric={metric} />
              </Grid>
            ))}
          </Grid>

          <Box sx={{ mb: 2, display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
            <TimeRangeSelect value={range} onChange={setRange} />
          </Box>

          <Grid container spacing={2}>
            {series.map((item) => (
              <Grid key={`${item.kind}|${item.instance}`} size={{ xs: 12, md: 6 }}>
                <MetricChart series={item} from={from} to={to} range={data.range} />
              </Grid>
            ))}
          </Grid>
        </>
      )}

      <HostDangerZone
        hostName={host.displayName}
        hostStatus={host.status}
        loading={actionLoading}
        onArchive={() => void performArchive()}
        onRevoke={() => void performRevoke()}
        onDelete={(confirmationName) => void performDelete(confirmationName)}
      />
      <EnrollmentCodeDialog
        enrollment={enrollment}
        title="Enrollment code"
        onClose={() => setEnrollment(null)}
      />
    </Box>
  );
}

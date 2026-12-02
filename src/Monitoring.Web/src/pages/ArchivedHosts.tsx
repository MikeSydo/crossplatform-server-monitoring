import {
  Alert,
  Box,
  Button,
  InputAdornment,
  Link as MuiLink,
  Paper,
  Snackbar,
  Stack,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  TextField,
  Tooltip,
  Typography,
} from '@mui/material';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { Link, useNavigate } from 'react-router';
import { listHosts, unarchiveHost } from '../api/hosts';
import type { HostSummary } from '../api/types';
import { StatusChip } from '../components/StatusChip';
import { EmptyState } from '../components/states/EmptyState';
import { ErrorState } from '../components/states/ErrorState';
import { LoadingState } from '../components/states/LoadingState';
import { formatDateTime } from '../utils/format';
import { formatRelativeTime } from '../utils/time';

export function ArchivedHosts() {
  const navigate = useNavigate();
  const [data, setData] = useState<HostSummary[] | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<Error | null>(null);
  const [search, setSearch] = useState('');
  const [restoringId, setRestoringId] = useState<string | null>(null);
  const [toastMessage, setToastMessage] = useState<string | null>(null);

  const loadData = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const hosts = await listHosts(true);
      setData(hosts);
    } catch (err) {
      setError(err instanceof Error ? err : new Error('Failed to load archived hosts.'));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadData();
  }, [loadData]);

  const handleRestore = async (host: HostSummary, e: React.MouseEvent) => {
    e.stopPropagation();
    setRestoringId(host.id);
    try {
      await unarchiveHost(host.id);
      setToastMessage(`Host "${host.displayName}" restored.`);
      await loadData();
    } catch (err) {
      setError(err instanceof Error ? err : new Error('Failed to restore host.'));
    } finally {
      setRestoringId(null);
    }
  };

  const filteredHosts = useMemo(() => {
    if (!data) return [];
    return data.filter((h) => {
      return (
        search === '' ||
        h.displayName.toLowerCase().includes(search.toLowerCase()) ||
        (h.hostname && h.hostname.toLowerCase().includes(search.toLowerCase()))
      );
    });
  }, [data, search]);

  let content;
  if (data) {
    if (data.length === 0) {
      content = (
        <EmptyState title="No archived hosts">
          <Typography color="text.secondary">
            Hosts that you archive from active monitoring will appear here.
          </Typography>
        </EmptyState>
      );
    } else {
      content = (
        <TableContainer component={Paper} variant="outlined" sx={{ bgcolor: 'background.paper' }}>
          <Table size="small">
            <TableHead>
              <TableRow>
                <TableCell sx={{ fontWeight: 600 }}>Name</TableCell>
                <TableCell sx={{ fontWeight: 600 }}>Hostname</TableCell>
                <TableCell sx={{ fontWeight: 600 }}>OS</TableCell>
                <TableCell sx={{ fontWeight: 600 }}>Status</TableCell>
                <TableCell sx={{ fontWeight: 600 }}>Last seen</TableCell>
                <TableCell align="right" sx={{ fontWeight: 600 }}>Actions</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {filteredHosts.map((host) => (
                <TableRow
                  key={host.id}
                  hover
                  onClick={() => navigate(`/hosts/${host.id}`)}
                  sx={{ cursor: 'pointer' }}
                >
                  <TableCell>
                    <MuiLink
                      component={Link}
                      to={`/hosts/${host.id}`}
                      onClick={(e) => e.stopPropagation()}
                      sx={{
                        fontWeight: 600,
                        color: 'primary.main',
                        textDecoration: 'none',
                        '&:hover': { textDecoration: 'underline' },
                      }}
                    >
                      {host.displayName}
                    </MuiLink>
                  </TableCell>
                  <TableCell sx={{ fontFamily: '"IBM Plex Mono", monospace', fontSize: 13, color: 'text.secondary' }}>
                    {host.hostname ?? '—'}
                  </TableCell>
                  <TableCell sx={{ color: 'text.secondary' }}>{host.osFamily ?? '—'}</TableCell>
                  <TableCell>
                    <StatusChip status={host.status} />
                  </TableCell>
                  <TableCell sx={{ color: 'text.secondary', fontSize: 13 }}>
                    <Tooltip title={host.lastSeenAt ? formatDateTime(host.lastSeenAt) : ''}>
                      <span>{host.lastSeenAt ? formatRelativeTime(host.lastSeenAt) : 'never'}</span>
                    </Tooltip>
                  </TableCell>
                  <TableCell align="right">
                    <Button
                      size="small"
                      variant="outlined"
                      color="primary"
                      disabled={restoringId === host.id}
                      onClick={(e) => void handleRestore(host, e)}
                      startIcon={
                        <svg
                          width="14"
                          height="14"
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
                      Restore
                    </Button>
                  </TableCell>
                </TableRow>
              ))}
              {filteredHosts.length === 0 && data.length > 0 && (
                <TableRow>
                  <TableCell colSpan={6} sx={{ py: 4, textAlign: 'center', color: 'text.secondary' }}>
                    No archived hosts match your search.
                  </TableCell>
                </TableRow>
              )}
            </TableBody>
          </Table>
        </TableContainer>
      );
    }
  } else if (error) {
    content = <ErrorState message={error.message} onRetry={loadData} />;
  } else if (loading) {
    content = <LoadingState />;
  }

  return (
    <Box sx={{ maxWidth: 1200, mx: 'auto' }}>
      <Stack direction="row" justifyContent="space-between" alignItems="center" sx={{ mb: 2 }}>
        <Box>
          <Typography variant="h1" component="h1">
            Archived hosts
          </Typography>
          {data && data.length > 0 && (
            <Typography variant="body2" color="text.secondary" sx={{ mt: 0.5 }}>
              {data.length} archived {data.length === 1 ? 'host' : 'hosts'}
            </Typography>
          )}
        </Box>
      </Stack>

      {data && data.length > 0 && (
        <Stack direction="row" spacing={1.5} sx={{ mb: 2 }}>
          <TextField
            size="small"
            placeholder="Search archived hosts"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            InputProps={{
              startAdornment: (
                <InputAdornment position="start" sx={{ color: 'text.secondary' }}>
                  <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round">
                    <circle cx="11" cy="11" r="7" />
                    <path d="M21 21l-4.35-4.35" />
                  </svg>
                </InputAdornment>
              ),
            }}
            sx={{ flex: 1, maxWidth: { sm: 320 } }}
          />
        </Stack>
      )}

      {data && error && <ErrorState message={error.message} onRetry={loadData} />}
      {content}

      <Snackbar
        open={toastMessage !== null}
        autoHideDuration={4000}
        onClose={() => setToastMessage(null)}
        anchorOrigin={{ vertical: 'bottom', horizontal: 'center' }}
      >
        <Alert severity="success" onClose={() => setToastMessage(null)} sx={{ width: '100%' }}>
          {toastMessage}
        </Alert>
      </Snackbar>
    </Box>
  );
}

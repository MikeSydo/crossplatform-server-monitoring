import {
  Box,
  Button,
  FormControl,
  InputAdornment,
  InputLabel,
  Link as MuiLink,
  MenuItem,
  Paper,
  Select,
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
import { useMemo, useState } from 'react';
import { Link, useNavigate } from 'react-router';
import type { CreateHostResponse, EnrollmentCodeResponse } from '../api/types';
import { CreateHostDialog } from '../components/CreateHostDialog';
import { EnrollmentCodeDialog } from '../components/EnrollmentCodeDialog';
import { StatusChip } from '../components/StatusChip';
import { EmptyState } from '../components/states/EmptyState';
import { ErrorState } from '../components/states/ErrorState';
import { LoadingState } from '../components/states/LoadingState';
import { useHosts } from '../hooks/useHosts';
import { formatDateTime } from '../utils/format';
import { formatRelativeTime } from '../utils/time';

export function HostList() {
  const navigate = useNavigate();
  const { data, error, loading, reload } = useHosts();
  const [creating, setCreating] = useState(false);
  const [enrollment, setEnrollment] = useState<EnrollmentCodeResponse | null>(null);
  const [search, setSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState<string>('all');

  const handleCreated = (response: CreateHostResponse) => {
    setCreating(false);
    setEnrollment(response);
    reload();
  };

  const filteredHosts = useMemo(() => {
    if (!data) return [];
    return data.filter((h) => {
      const matchesSearch =
        search === '' ||
        h.displayName.toLowerCase().includes(search.toLowerCase()) ||
        (h.hostname && h.hostname.toLowerCase().includes(search.toLowerCase()));
      const matchesStatus = statusFilter === 'all' || h.status.toLowerCase() === statusFilter.toLowerCase();
      return matchesSearch && matchesStatus;
    });
  }, [data, search, statusFilter]);

  const onlineCount = useMemo(() => {
    return data ? data.filter((h) => h.status === 'Online').length : 0;
  }, [data]);

  let content;
  if (data) {
    if (data.length === 0) {
      content = (
        <EmptyState title="No hosts yet">
          <Typography color="text.secondary" sx={{ mb: 2 }}>
            Create a host to get an enrollment code for an agent.
          </Typography>
          <Button variant="contained" onClick={() => setCreating(true)}>
            Create host
          </Button>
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
                </TableRow>
              ))}
              {filteredHosts.length === 0 && data.length > 0 && (
                <TableRow>
                  <TableCell colSpan={5} sx={{ py: 4, textAlign: 'center', color: 'text.secondary' }}>
                    No hosts match your search or filter.
                  </TableCell>
                </TableRow>
              )}
            </TableBody>
          </Table>
        </TableContainer>
      );
    }
  } else if (error) {
    content = <ErrorState message={error.message} onRetry={reload} />;
  } else if (loading) {
    content = <LoadingState />;
  }

  return (
    <Box sx={{ maxWidth: 1200, mx: 'auto' }}>
      <Stack direction="row" justifyContent="space-between" alignItems="center" sx={{ mb: 2 }}>
        <Box>
          <Typography variant="h1" component="h1">
            Hosts
          </Typography>
          {data && data.length > 0 && (
            <Typography variant="body2" color="text.secondary" sx={{ mt: 0.5 }}>
              {data.length} {data.length === 1 ? 'host' : 'hosts'} · {onlineCount} online
            </Typography>
          )}
        </Box>
        <Button
          variant="contained"
          onClick={() => setCreating(true)}
          startIcon={
            <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round">
              <path d="M12 5v14M5 12h14" />
            </svg>
          }
          sx={{ fontWeight: 500 }}
        >
          Create host
        </Button>
      </Stack>

      {data && data.length > 0 && (
        <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5} sx={{ mb: 2 }}>
          <TextField
            size="small"
            placeholder="Search hosts"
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

          <FormControl size="small" sx={{ minWidth: 140 }}>
            <InputLabel id="status-filter-label">Status</InputLabel>
            <Select
              labelId="status-filter-label"
              id="status-filter"
              value={statusFilter}
              label="Status"
              onChange={(e) => setStatusFilter(e.target.value)}
            >
              <MenuItem value="all">All</MenuItem>
              <MenuItem value="online">Online</MenuItem>
              <MenuItem value="offline">Offline</MenuItem>
              <MenuItem value="pending">Pending</MenuItem>
              <MenuItem value="revoked">Revoked</MenuItem>
            </Select>
          </FormControl>
        </Stack>
      )}

      {data && error && <ErrorState message={error.message} onRetry={reload} />}
      {content}

      <CreateHostDialog open={creating} onClose={() => setCreating(false)} onCreated={handleCreated} />
      <EnrollmentCodeDialog
        enrollment={enrollment}
        title="Host created"
        onClose={() => setEnrollment(null)}
      />
    </Box>
  );
}

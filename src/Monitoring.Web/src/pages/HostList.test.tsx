import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/errors';
import * as hostsApi from '../api/hosts';
import type { HostSummary } from '../api/types';
import { HostList } from './HostList';

vi.mock('../api/hosts');

const host = (overrides: Partial<HostSummary>): HostSummary => ({
  id: 'id-1',
  displayName: 'web-01',
  hostname: 'web-01.local',
  osFamily: 'Linux',
  status: 'Online',
  lastSeenAt: '2026-01-01T12:00:00Z',
  ...overrides,
});

const renderPage = () =>
  render(
    <MemoryRouter>
      <HostList />
    </MemoryRouter>,
  );

beforeEach(() => {
  vi.resetAllMocks();
});

describe('HostList', () => {
  it('shows a loading indicator first', () => {
    vi.mocked(hostsApi.listHosts).mockReturnValue(new Promise(() => {}));

    renderPage();

    expect(screen.getByRole('status', { name: 'Loading' })).toBeInTheDocument();
  });

  it('shows hosts with their statuses', async () => {
    vi.mocked(hostsApi.listHosts).mockResolvedValue([
      host({}),
      host({ id: 'id-2', displayName: 'db-01', status: 'Offline' }),
      host({ id: 'id-3', displayName: 'new-01', status: 'Pending', hostname: null, lastSeenAt: null }),
    ]);

    renderPage();

    expect(await screen.findByRole('link', { name: 'web-01' })).toHaveAttribute('href', '/hosts/id-1');
    expect(screen.getByText('Online')).toBeInTheDocument();
    expect(screen.getByText('Offline')).toBeInTheDocument();
    expect(screen.getByText('Pending')).toBeInTheDocument();
    expect(screen.getByText('never')).toBeInTheDocument();
  });

  it('shows the empty state', async () => {
    vi.mocked(hostsApi.listHosts).mockResolvedValue([]);

    renderPage();

    expect(await screen.findByText('No hosts yet')).toBeInTheDocument();
  });

  it('shows an error and retries', async () => {
    vi.mocked(hostsApi.listHosts)
      .mockRejectedValueOnce(new ApiError(0, 'network_error', 'The server is not reachable.'))
      .mockResolvedValue([host({})]);

    renderPage();

    expect(await screen.findByText('The server is not reachable.')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByRole('link', { name: 'web-01' })).toBeInTheDocument();
  });

  it('creates a host, shows the code once, and forgets it after closing', async () => {
    vi.mocked(hostsApi.listHosts).mockResolvedValue([]);
    vi.mocked(hostsApi.createHost).mockResolvedValue({
      hostId: 'new-id',
      enrollmentCode: 'SECRET-CODE-123',
      expiresAt: '2026-01-01T12:30:00Z',
    });

    renderPage();
    await userEvent.click(await screen.findByRole('button', { name: 'Create host' }));
    await userEvent.type(screen.getByLabelText('Display name'), 'api-01');
    await userEvent.click(screen.getByRole('button', { name: 'Create' }));

    const dialog = await screen.findByRole('dialog', { name: 'Host created' });
    expect(hostsApi.createHost).toHaveBeenCalledWith('api-01');
    expect(within(dialog).getByText('SECRET-CODE-123')).toBeInTheDocument();
    expect(
      within(dialog).getByText(`agent enroll --server ${window.location.origin} --code SECRET-CODE-123`),
    ).toBeInTheDocument();

    await userEvent.click(within(dialog).getByRole('button', { name: 'Done' }));

    await waitFor(() => expect(screen.queryByText('SECRET-CODE-123')).not.toBeInTheDocument());
    expect(window.location.href).not.toContain('SECRET-CODE-123');
  });

  it('explains when the create endpoint is not available', async () => {
    vi.mocked(hostsApi.listHosts).mockResolvedValue([]);
    vi.mocked(hostsApi.createHost).mockRejectedValue(new ApiError(404, 'http_404', 'Not Found'));

    renderPage();
    await userEvent.click(await screen.findByRole('button', { name: 'Create host' }));
    await userEvent.type(screen.getByLabelText('Display name'), 'api-01');
    await userEvent.click(screen.getByRole('button', { name: 'Create' }));

    expect(await screen.findByText(/Development environment/)).toBeInTheDocument();
  });
});

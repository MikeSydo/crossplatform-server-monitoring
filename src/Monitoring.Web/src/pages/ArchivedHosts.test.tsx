import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import * as hostsApi from '../api/hosts';
import type { HostSummary } from '../api/types';
import { ArchivedHosts } from './ArchivedHosts';

vi.mock('../api/hosts');

const archivedHost: HostSummary = {
  id: 'arch-1',
  displayName: 'old-server',
  hostname: 'old-server.local',
  osFamily: 'Linux',
  status: 'Archived',
  lastSeenAt: '2026-01-01T12:00:00Z',
};

const renderPage = () =>
  render(
    <MemoryRouter>
      <ArchivedHosts />
    </MemoryRouter>,
  );

beforeEach(() => {
  vi.resetAllMocks();
});

describe('ArchivedHosts', () => {
  it('shows empty state when no hosts are archived', async () => {
    vi.mocked(hostsApi.listHosts).mockResolvedValue([]);
    renderPage();

    expect(await screen.findByText('No archived hosts')).toBeInTheDocument();
  });

  it('renders archived hosts and restores one on click', async () => {
    vi.mocked(hostsApi.listHosts)
      .mockResolvedValueOnce([archivedHost])
      .mockResolvedValueOnce([]);
    vi.mocked(hostsApi.unarchiveHost).mockResolvedValue(undefined);

    renderPage();

    expect(await screen.findByText('old-server')).toBeInTheDocument();
    expect(screen.getByText('Archived')).toBeInTheDocument();

    const restoreBtn = screen.getByRole('button', { name: 'Restore' });
    await userEvent.click(restoreBtn);

    expect(hostsApi.unarchiveHost).toHaveBeenCalledWith('arch-1');
    await waitFor(() => {
      expect(screen.getByText('No archived hosts')).toBeInTheDocument();
    });
  });
});

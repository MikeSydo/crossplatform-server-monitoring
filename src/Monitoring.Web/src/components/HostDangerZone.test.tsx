import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { HostStatus } from '../api/types';
import { HostDangerZone } from './HostDangerZone';

const callbacks = {
  onArchive: vi.fn(),
  onRevoke: vi.fn(),
  onDelete: vi.fn(),
};

const renderDangerZone = (hostStatus: HostStatus = 'Online', loading = false) =>
  render(
    <HostDangerZone
      hostName="web-01"
      hostStatus={hostStatus}
      loading={loading}
      {...callbacks}
    />,
  );

beforeEach(() => {
  vi.resetAllMocks();
});

describe('HostDangerZone', () => {
  it('shows action buttons without an always-visible confirmation field', () => {
    renderDangerZone();

    expect(screen.getByRole('button', { name: 'Archive host' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Revoke agent token' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Delete host permanently' })).toBeInTheDocument();
    expect(screen.queryByRole('textbox')).not.toBeInTheDocument();
  });

  it.each([
    ['Archive host', 'I understand, archive this host', callbacks.onArchive],
    ['Revoke agent token', 'Revoke agent token', callbacks.onRevoke],
    ['Delete host permanently', 'Delete host permanently', callbacks.onDelete],
  ])('%s requires exact display-name confirmation', async (action, confirmAction, callback) => {
    renderDangerZone();

    await userEvent.click(screen.getByRole('button', { name: action }));
    const dialog = screen.getByRole('dialog');
    const nameField = within(dialog).getByRole('textbox', { name: 'Type the host name to confirm' });
    const confirmButton = within(dialog).getByRole('button', { name: confirmAction });

    expect(confirmButton).toBeDisabled();
    await userEvent.type(nameField, 'web-0');
    expect(confirmButton).toBeDisabled();
    expect(callback).not.toHaveBeenCalled();

    await userEvent.type(nameField, '1');
    expect(confirmButton).toBeEnabled();
    await userEvent.click(confirmButton);

    expect(callback).toHaveBeenCalledTimes(1);
  });

  it('closes the confirmation dialog without invoking an action when canceled', async () => {
    renderDangerZone();

    await userEvent.click(screen.getByRole('button', { name: 'Revoke agent token' }));
    const dialog = screen.getByRole('dialog');
    await userEvent.type(
      within(dialog).getByRole('textbox', { name: 'Type the host name to confirm' }),
      'web-01',
    );
    await userEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(callbacks.onRevoke).not.toHaveBeenCalled();
  });

  it.each([
    ['Pending', true, false, true],
    ['Revoked', true, false, true],
    ['Archived', false, false, true],
  ] as const)(
    'shows only applicable actions for a %s host',
    (status, canArchive, canRevoke, canDelete) => {
      renderDangerZone(status);

      expect(screen.queryByRole('button', { name: 'Archive host' }) !== null).toBe(canArchive);
      expect(screen.queryByRole('button', { name: 'Revoke agent token' }) !== null).toBe(canRevoke);
      expect(screen.queryByRole('button', { name: 'Delete host permanently' }) !== null).toBe(canDelete);
    },
  );

  it('disables actions while an operation is pending', () => {
    renderDangerZone('Online', true);

    expect(screen.getByRole('button', { name: 'Archive host' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Revoke agent token' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Delete host permanently' })).toBeDisabled();
  });
});

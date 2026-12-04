import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/errors';
import * as hostsApi from '../api/hosts';
import * as metricsApi from '../api/metrics';
import type { HostDetail as HostDetailDto, LatestMetric, MetricSeries } from '../api/types';
import { HostDetail } from './HostDetail';

vi.mock('../api/hosts');
vi.mock('../api/metrics');
// The chart needs real layout. Its data handling is covered here through the stub.
vi.mock('../components/MetricChart', () => ({
  MetricChart: ({ series, from, to }: { series: MetricSeries; from: Date; to: Date }) => (
    <div data-testid="chart" data-span={to.getTime() - from.getTime()}>
      {`${series.kind}:${series.instance}:${series.points.length}`}
    </div>
  ),
}));

const host: HostDetailDto = {
  id: 'h1',
  displayName: 'web-01',
  hostname: 'web-01.local',
  osFamily: 'Linux',
  osVersion: 'Ubuntu 24.04',
  agentVersion: '1.0.0',
  status: 'Online',
  createdAt: '2026-01-01T10:00:00Z',
  enrolledAt: '2026-01-01T10:05:00Z',
  lastSeenAt: '2026-01-01T12:00:00Z',
};

const latest: LatestMetric[] = [
  { kind: 'cpu.usage', unit: 'percent', instance: '', ts: '2026-01-01T12:00:00Z', value: 42.5 },
  { kind: 'net.rx', unit: 'bytes_per_second', instance: 'eth0', ts: '2026-01-01T12:00:00Z', value: 2048 },
];

const seriesFor = (m: LatestMetric): MetricSeries => ({
  kind: m.kind,
  unit: m.unit,
  instance: m.instance,
  bucketSeconds: 10,
  points: [
    { ts: '2026-01-01T11:59:00Z', value: 1 },
    { ts: '2026-01-01T11:59:30Z', value: null },
    { ts: '2026-01-01T12:00:00Z', value: 2 },
  ],
});

const renderPage = () =>
  render(
    <MemoryRouter initialEntries={['/hosts/h1']}>
      <Routes>
        <Route path="/" element={<div>Hosts List</div>} />
        <Route path="hosts/:id" element={<HostDetail />} />
      </Routes>
    </MemoryRouter>,
  );

beforeEach(() => {
  vi.resetAllMocks();
  vi.mocked(hostsApi.getHost).mockResolvedValue(host);
  vi.mocked(metricsApi.getLatestMetrics).mockResolvedValue(latest);
  vi.mocked(metricsApi.getMetricSeries).mockImplementation((_, query) =>
    Promise.resolve(seriesFor(latest.find((m) => m.kind === query.kind)!)),
  );
});

describe('HostDetail', () => {
  it.each(['Pending', 'Revoked'] as const)('allows issuing an enrollment code for a %s host', async (status) => {
    vi.mocked(hostsApi.getHost).mockResolvedValue({ ...host, status });
    vi.mocked(hostsApi.issueEnrollmentCode).mockResolvedValue({
      enrollmentCode: 'RENEW-CODE-123',
      expiresAt: '2026-01-01T13:00:00Z',
    });

    renderPage();

    const enrollButton = await screen.findByRole('button', { name: 'Enroll' });
    expect(enrollButton).toBeEnabled();
    await userEvent.click(enrollButton);

    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).getByRole('heading', { name: 'Enrollment code' })).toBeInTheDocument();
    expect(within(dialog).getByText('RENEW-CODE-123')).toBeInTheDocument();
    expect(hostsApi.issueEnrollmentCode).toHaveBeenCalledWith('h1');
  });

  it.each(['Online', 'Offline', 'Archived'] as const)('disables Enroll for a %s host', async (status) => {
    vi.mocked(hostsApi.getHost).mockResolvedValue({ ...host, status });

    renderPage();

    expect(await screen.findByRole('button', { name: 'Enroll' })).toBeDisabled();
    expect(hostsApi.issueEnrollmentCode).not.toHaveBeenCalled();
  });

  it('shows an enrollment-code error and allows retrying', async () => {
    vi.mocked(hostsApi.getHost).mockResolvedValue({ ...host, status: 'Revoked' });
    vi.mocked(hostsApi.issueEnrollmentCode).mockRejectedValueOnce(new Error('Could not issue enrollment code.'));

    renderPage();

    await userEvent.click(await screen.findByRole('button', { name: 'Enroll' }));

    expect(await screen.findByText('Could not issue enrollment code.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Enroll' })).toBeEnabled();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('shows metadata, current values with units, and a chart per series', async () => {
    renderPage();

    expect(await screen.findByRole('heading', { name: 'web-01' })).toBeInTheDocument();
    expect(screen.getByText('Online')).toBeInTheDocument();
    expect(screen.getByText('42.5 %')).toBeInTheDocument();
    expect(screen.getByText('2.0 KB/s')).toBeInTheDocument();
    const charts = await screen.findAllByTestId('chart');
    expect(charts.map((c) => c.textContent)).toEqual(['cpu.usage::3', 'net.rx:eth0:3']);
  });

  it('requests new data when the period changes', async () => {
    renderPage();
    await screen.findAllByTestId('chart');
    const first = vi.mocked(metricsApi.getMetricSeries).mock.calls[0][1];
    expect(first.to.getTime() - first.from.getTime()).toBe(60 * 60_000);

    await userEvent.click(screen.getByRole('button', { name: '6 hours' }));

    await waitFor(() => {
      const last = vi.mocked(metricsApi.getMetricSeries).mock.calls.at(-1)![1];
      expect(last.to.getTime() - last.from.getTime()).toBe(6 * 60 * 60_000);
    });
    await waitFor(() => {
      const spans = screen.getAllByTestId('chart').map((c) => Number(c.dataset.span));
      expect(spans.every((span) => span === 6 * 60 * 60_000)).toBe(true);
    });
  });

  it('shows the empty state for a host without series', async () => {
    vi.mocked(metricsApi.getLatestMetrics).mockResolvedValue([]);

    renderPage();

    expect(await screen.findByText('No metrics yet')).toBeInTheDocument();
    expect(screen.queryByTestId('chart')).not.toBeInTheDocument();
  });

  it('shows the not found page for an unknown host', async () => {
    vi.mocked(hostsApi.getHost).mockRejectedValue(new ApiError(404, 'host_not_found', 'No host.'));

    renderPage();

    expect(await screen.findByText('Page not found')).toBeInTheDocument();
  });

  it('shows an error and retries', async () => {
    vi.mocked(hostsApi.getHost)
      .mockRejectedValueOnce(new ApiError(500, 'http_500', 'Server error.'))
      .mockResolvedValue(host);

    renderPage();

    expect(await screen.findByText('Server error.')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByRole('heading', { name: 'web-01' })).toBeInTheDocument();
  });

  it('shows a loading indicator first', () => {
    vi.mocked(hostsApi.getHost).mockReturnValue(new Promise(() => {}));

    renderPage();

    expect(screen.getByRole('status', { name: 'Loading' })).toBeInTheDocument();
  });

  it('connected host archive requires exact display-name confirmation', async () => {
    vi.mocked(hostsApi.archiveHost).mockResolvedValue(undefined);
    renderPage();

    const archiveBtn = await screen.findByRole('button', { name: 'Archive host' });
    expect(screen.queryByRole('button', { name: /^Archive$/ })).not.toBeInTheDocument();

    await userEvent.click(archiveBtn);
    expect(screen.getByText('Archive host?')).toBeInTheDocument();
    expect(hostsApi.archiveHost).not.toHaveBeenCalled();

    const dialog = screen.getByRole('dialog');
    const confirmation = within(dialog).getByRole('textbox', { name: 'Type the host name to confirm' });
    const confirmButton = within(dialog).getByRole('button', { name: 'I understand, archive this host' });
    await userEvent.type(confirmation, 'web-0');
    expect(confirmButton).toBeDisabled();
    expect(hostsApi.archiveHost).not.toHaveBeenCalled();

    await userEvent.type(confirmation, '1');
    await userEvent.click(confirmButton);

    await waitFor(() => expect(hostsApi.archiveHost).toHaveBeenCalledWith('h1'));
  });

  it('pending host archive also requires exact display-name confirmation', async () => {
    vi.mocked(hostsApi.getHost).mockResolvedValue({
      ...host,
      status: 'Pending',
      enrolledAt: null,
      lastSeenAt: null,
    });
    vi.mocked(hostsApi.archiveHost).mockResolvedValue(undefined);

    renderPage();

    const archiveBtn = await screen.findByRole('button', { name: 'Archive host' });
    await userEvent.click(archiveBtn);

    const dialog = screen.getByRole('dialog');
    expect(hostsApi.archiveHost).not.toHaveBeenCalled();
    await userEvent.type(
      within(dialog).getByRole('textbox', { name: 'Type the host name to confirm' }),
      'web-01',
    );
    await userEvent.click(within(dialog).getByRole('button', { name: 'I understand, archive this host' }));

    await waitFor(() => expect(hostsApi.archiveHost).toHaveBeenCalledWith('h1'));
  });

  it('requires the exact host name before permanent deletion', async () => {
    vi.mocked(hostsApi.deleteHost).mockResolvedValue(undefined);

    renderPage();

    const deleteBtn = await screen.findByRole('button', { name: 'Delete host permanently' });
    expect(screen.queryByRole('textbox')).not.toBeInTheDocument();

    await userEvent.click(deleteBtn);
    const dialog = screen.getByRole('dialog');
    const confirmation = within(dialog).getByRole('textbox', { name: 'Type the host name to confirm' });
    const confirmButton = within(dialog).getByRole('button', { name: 'Delete host permanently' });
    expect(confirmButton).toBeDisabled();

    await userEvent.type(confirmation, 'web-0');
    expect(confirmButton).toBeDisabled();

    await userEvent.type(confirmation, '1');
    expect(confirmButton).toBeEnabled();
    await userEvent.click(confirmButton);

    await waitFor(() => expect(hostsApi.deleteHost).toHaveBeenCalledWith('h1', 'web-01'));
  });

  it('revokes an active host only after exact display-name confirmation', async () => {
    vi.mocked(hostsApi.revokeHost).mockResolvedValue(undefined);
    renderPage();

    await userEvent.click(await screen.findByRole('button', { name: 'Revoke agent token' }));
    const dialog = screen.getByRole('dialog');
    const confirmation = within(dialog).getByRole('textbox', { name: 'Type the host name to confirm' });
    const confirmButton = within(dialog).getByRole('button', { name: 'Revoke agent token' });
    expect(hostsApi.revokeHost).not.toHaveBeenCalled();

    await userEvent.type(confirmation, 'web-01');
    await userEvent.click(confirmButton);

    await waitFor(() => expect(hostsApi.revokeHost).toHaveBeenCalledWith('h1'));
  });

  it('shows a revoke error and allows retrying', async () => {
    vi.mocked(hostsApi.revokeHost).mockRejectedValueOnce(new Error('Revocation failed.'));
    renderPage();

    await userEvent.click(await screen.findByRole('button', { name: 'Revoke agent token' }));
    const dialog = screen.getByRole('dialog');
    await userEvent.type(
      within(dialog).getByRole('textbox', { name: 'Type the host name to confirm' }),
      'web-01',
    );
    await userEvent.click(within(dialog).getByRole('button', { name: 'Revoke agent token' }));

    expect(await screen.findByText('Revocation failed.')).toBeInTheDocument();
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(screen.getByRole('button', { name: 'Revoke agent token' })).toBeEnabled();
  });

  it('offers the danger zone for archived hosts', async () => {
    vi.mocked(hostsApi.getHost).mockResolvedValue({ ...host, status: 'Archived' });

    renderPage();

    expect(await screen.findByRole('heading', { name: 'Danger zone' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Archive host' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Revoke agent token' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Delete host permanently' })).toBeEnabled();
  });
});

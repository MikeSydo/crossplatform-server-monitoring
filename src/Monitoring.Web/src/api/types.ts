// Mirrors Monitoring.Shared/Contracts (camelCase JSON, timestamps as ISO 8601 strings).

export type HostStatus = 'Pending' | 'Online' | 'Offline' | 'Revoked' | 'Archived';

export interface HostSummary {
  id: string;
  displayName: string;
  hostname: string | null;
  osFamily: string | null;
  status: HostStatus;
  lastSeenAt: string | null;
}

export interface HostDetail {
  id: string;
  displayName: string;
  hostname: string | null;
  osFamily: string | null;
  osVersion: string | null;
  agentVersion: string | null;
  status: HostStatus;
  createdAt: string;
  enrolledAt: string | null;
  lastSeenAt: string | null;
}

export type MetricKindCode = 'cpu.usage' | 'mem.used' | 'disk.used' | 'net.rx' | 'net.tx';

export interface LatestMetric {
  kind: MetricKindCode;
  unit: 'percent' | 'bytes_per_second';
  instance: string;
  ts: string;
  value: number;
}

export interface MetricPoint {
  ts: string;
  /** Null marks a gap in the data. */
  value: number | null;
}

export interface MetricSeries {
  kind: MetricKindCode;
  unit: 'percent' | 'bytes_per_second';
  instance: string;
  bucketSeconds: number;
  points: MetricPoint[];
}

export interface EnrollmentCodeResponse {
  enrollmentCode: string;
  expiresAt: string;
}

export interface CreateHostResponse extends EnrollmentCodeResponse {
  hostId: string;
}

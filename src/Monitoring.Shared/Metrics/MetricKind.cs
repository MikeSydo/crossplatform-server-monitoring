namespace Monitoring.Shared.Metrics;

/// <summary>Metric kind IDs, equal to <c>telemetry.metric_kind.id</c> (TELEMETRY_PIPELINE.md section 6).</summary>
public enum MetricKind : byte
{
    CpuUsage = 1,
    MemUsed = 2,
    DiskUsed = 3,
    NetRx = 4,
    NetTx = 5,
}

using Monitoring.Agent.Mock;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Tests.Unit.Backend;

internal static class TestBatches
{
    public const long Start = 1_760_000_000;

    // Layout of a one-series raw batch: header, one 11-byte section, then the stream.
    public const int SectionOffset = ProtocolConstants.HeaderSize;
    public const int StreamOffset = SectionOffset + ProtocolConstants.SeriesSectionSize;

    public static MetricPoint[] Points(long start, int count, double baseValue) =>
        Enumerable.Range(0, count).Select(i => new MetricPoint(start + i, baseValue + i * 0.25)).ToArray();

    public static byte[] Raw(Guid hostId, params (MetricKind Kind, MetricPoint[] Points)[] series) =>
        Raw(hostId, Guid.CreateVersion7(), series);

    public static byte[] Raw(Guid hostId, Guid batchId, params (MetricKind Kind, MetricPoint[] Points)[] series) =>
        RawBatchAssembler.Build(
            hostId,
            batchId,
            series.Select(s => (s.Kind, (ReadOnlyMemory<MetricPoint>)s.Points)).ToArray());

    public static byte[] OneSeries(Guid hostId, int count = 10) =>
        Raw(hostId, (MetricKind.CpuUsage, Points(Start, count, 10)));
}

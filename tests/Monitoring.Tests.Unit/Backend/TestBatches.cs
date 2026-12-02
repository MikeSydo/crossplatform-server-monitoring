using Monitoring.Agent.Pipeline;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;
using Monitoring.Tests.Unit.Gorilla;

namespace Monitoring.Tests.Unit.Backend;

internal static class TestBatches
{
    public const long Start = 1_760_000_000;

    // Layout of a one-series raw batch: header, one 13-byte section, then the stream.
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

    public static byte[] Optimized(Guid hostId, AlgorithmId algorithm, params OptimizedSeries[] series) =>
        Optimized(hostId, Guid.CreateVersion7(), algorithm, series);

    /// <summary>Builds a Gorilla-coded batch from hand-picked knots, bypassing the filters.</summary>
    public static byte[] Optimized(Guid hostId, Guid batchId, AlgorithmId algorithm, params OptimizedSeries[] series)
    {
        var streams = series.Select(s => GorillaTestSupport.Encode(s.Knots)).ToArray();
        var body = new byte[ProtocolConstants.HeaderSize + streams.Sum(s => ProtocolConstants.SeriesSectionSize + s.Length)];
        var writer = new BatchEnvelopeWriter(body, new BatchHeader(algorithm, hostId, batchId, (byte)series.Length));
        for (var i = 0; i < series.Length; i++)
        {
            var section = new SeriesSection(
                series[i].Kind,
                series[i].Epsilon,
                (ushort)(series[i].RawCount ?? series[i].Knots.Length),
                (ushort)series[i].Knots.Length,
                (ushort)series[i].AnchorCount,
                (ushort)streams[i].Length);
            Assert.True(writer.TryAddSeries(section, streams[i]));
        }

        return body;
    }
}

/// <summary>One series of a hand-built optimized batch. The raw count defaults to the knot count.</summary>
internal sealed record OptimizedSeries(
    MetricKind Kind,
    MetricPoint[] Knots,
    float Epsilon = 0.5f,
    int? RawCount = null,
    int AnchorCount = 0);

using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Agent.Pipeline;

/// <summary>Seals one flush window of points into a raw-binary (algorithm 0) envelope.</summary>
public static class RawBatchAssembler
{
    // The stream length field is 16 bits, so a series holds at most 4095 raw points per batch.
    public const int MaxPointsPerSeries = ushort.MaxValue / ProtocolConstants.RawPointSize;

    public static byte[] Build(Guid hostId, Guid batchId, IReadOnlyList<(MetricKind Kind, ReadOnlyMemory<MetricPoint> Points)> series)
    {
        var present = series.Where(s => !s.Points.IsEmpty).ToArray();
        var total = ProtocolConstants.HeaderSize
            + present.Sum(s => ProtocolConstants.SeriesSectionSize + s.Points.Length * ProtocolConstants.RawPointSize);

        var body = new byte[total];
        var writer = new BatchEnvelopeWriter(body, new BatchHeader(AlgorithmId.Raw, hostId, batchId, (byte)present.Length));
        foreach (var (kind, points) in present)
        {
            if (points.Length > MaxPointsPerSeries)
            {
                throw new ArgumentException($"A series holds at most {MaxPointsPerSeries} raw points per batch.", nameof(series));
            }

            var stream = new byte[points.Length * ProtocolConstants.RawPointSize];
            for (var i = 0; i < points.Length; i++)
            {
                RawPointCodec.Write(stream.AsSpan(i * ProtocolConstants.RawPointSize), points.Span[i]);
            }

            var section = new SeriesSection(kind, 0f, (ushort)points.Length, (ushort)points.Length, 0, (ushort)stream.Length);
            writer.TryAddSeries(section, stream);
        }

        return body;
    }
}

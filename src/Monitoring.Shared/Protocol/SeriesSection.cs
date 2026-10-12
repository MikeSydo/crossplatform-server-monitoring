using System.Buffers.Binary;
using Monitoring.Shared.Metrics;

namespace Monitoring.Shared.Protocol;

/// <summary>Fixed 13-byte section header that precedes each series stream.</summary>
public readonly record struct SeriesSection(
    MetricKind Kind,
    float Epsilon,
    ushort RawCount,
    ushort KnotCount,
    ushort AnchorCount,
    ushort StreamLength)
{
    public static void Write(Span<byte> destination, in SeriesSection section)
    {
        if (destination.Length < ProtocolConstants.SeriesSectionSize)
        {
            throw new ArgumentException("Destination is smaller than a series section.", nameof(destination));
        }

        destination[0] = (byte)section.Kind;
        BinaryPrimitives.WriteSingleLittleEndian(destination.Slice(1, 4), section.Epsilon);
        BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(5, 2), section.RawCount);
        BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(7, 2), section.KnotCount);
        BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(9, 2), section.AnchorCount);
        BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(11, 2), section.StreamLength);
    }

    public static EnvelopeError TryRead(ReadOnlySpan<byte> source, out SeriesSection section)
    {
        section = default;
        if (source.Length < ProtocolConstants.SeriesSectionSize)
        {
            return EnvelopeError.TruncatedSection;
        }

        if (source[0] is < (byte)MetricKind.CpuUsage or > (byte)MetricKind.NetTx)
        {
            return EnvelopeError.UnknownMetricKind;
        }

        var epsilon = BinaryPrimitives.ReadSingleLittleEndian(source.Slice(1, 4));
        if (!float.IsFinite(epsilon) || epsilon < 0)
        {
            return EnvelopeError.InvalidEpsilon;
        }

        var knotCount = BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(7, 2));
        var anchorCount = BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(9, 2));
        if (anchorCount > knotCount)
        {
            return EnvelopeError.InvalidAnchorCount;
        }

        section = new SeriesSection(
            (MetricKind)source[0],
            epsilon,
            BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(5, 2)),
            knotCount,
            anchorCount,
            BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(11, 2)));
        return EnvelopeError.None;
    }
}

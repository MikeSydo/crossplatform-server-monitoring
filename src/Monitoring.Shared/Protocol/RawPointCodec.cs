using System.Buffers.Binary;
using Monitoring.Shared.Metrics;

namespace Monitoring.Shared.Protocol;

/// <summary>Stream format of the raw-binary algorithm: little-endian int64 seconds, then little-endian float64.</summary>
public static class RawPointCodec
{
    public static void Write(Span<byte> destination, in MetricPoint point)
    {
        BinaryPrimitives.WriteInt64LittleEndian(destination[..8], point.Timestamp);
        BinaryPrimitives.WriteDoubleLittleEndian(destination.Slice(8, 8), point.Value);
    }

    public static MetricPoint Read(ReadOnlySpan<byte> source) => new(
        BinaryPrimitives.ReadInt64LittleEndian(source[..8]),
        BinaryPrimitives.ReadDoubleLittleEndian(source.Slice(8, 8)));

    /// <summary>True when the stream holds a whole number of points.</summary>
    public static bool TryGetCount(ReadOnlySpan<byte> stream, out int count)
    {
        count = stream.Length / ProtocolConstants.RawPointSize;
        return stream.Length % ProtocolConstants.RawPointSize == 0;
    }
}

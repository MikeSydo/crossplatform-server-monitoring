namespace Monitoring.Shared.Protocol;

/// <summary>Fixed 37-byte batch header. UUIDs use RFC 4122 byte order.</summary>
public readonly record struct BatchHeader(AlgorithmId Algorithm, Guid HostId, Guid BatchId, byte SeriesCount)
{
    public static void Write(Span<byte> destination, in BatchHeader header)
    {
        if (destination.Length < ProtocolConstants.HeaderSize)
        {
            throw new ArgumentException("Destination is smaller than the batch header.", nameof(destination));
        }

        destination[0] = ProtocolConstants.MagicFirst;
        destination[1] = ProtocolConstants.MagicSecond;
        destination[2] = ProtocolConstants.Version;
        destination[3] = (byte)header.Algorithm;
        header.HostId.TryWriteBytes(destination.Slice(4, 16), bigEndian: true, out _);
        header.BatchId.TryWriteBytes(destination.Slice(20, 16), bigEndian: true, out _);
        destination[36] = header.SeriesCount;
    }

    public static EnvelopeError TryRead(ReadOnlySpan<byte> source, out BatchHeader header)
    {
        header = default;
        if (source.Length < ProtocolConstants.HeaderSize)
        {
            return EnvelopeError.TooShort;
        }

        if (source[0] != ProtocolConstants.MagicFirst || source[1] != ProtocolConstants.MagicSecond)
        {
            return EnvelopeError.BadMagic;
        }

        if (source[2] != ProtocolConstants.Version)
        {
            return EnvelopeError.UnsupportedVersion;
        }

        if (source[3] > (byte)AlgorithmId.Gorilla)
        {
            return EnvelopeError.UnknownAlgorithm;
        }

        header = new BatchHeader(
            (AlgorithmId)source[3],
            new Guid(source.Slice(4, 16), bigEndian: true),
            new Guid(source.Slice(20, 16), bigEndian: true),
            source[36]);
        return EnvelopeError.None;
    }
}

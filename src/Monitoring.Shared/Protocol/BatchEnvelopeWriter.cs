namespace Monitoring.Shared.Protocol;

/// <summary>Writes a batch envelope into a caller-owned buffer without allocating.</summary>
public ref struct BatchEnvelopeWriter
{
    private readonly Span<byte> _buffer;
    private int _position;
    private int _remainingSeries;

    public BatchEnvelopeWriter(Span<byte> buffer, in BatchHeader header)
    {
        BatchHeader.Write(buffer, header);
        _buffer = buffer;
        _position = ProtocolConstants.HeaderSize;
        _remainingSeries = header.SeriesCount;
    }

    public readonly int Length => _position;

    public readonly bool IsComplete => _remainingSeries == 0;

    public readonly ReadOnlySpan<byte> Written => _buffer[.._position];

    /// <summary>Appends a section and its stream. Returns false when the series count is exhausted, the stream length does not match the section, or the buffer is too small.</summary>
    public bool TryAddSeries(in SeriesSection section, ReadOnlySpan<byte> stream)
    {
        if (_remainingSeries == 0 || stream.Length != section.StreamLength)
        {
            return false;
        }

        if (_buffer.Length - _position < ProtocolConstants.SeriesSectionSize + stream.Length)
        {
            return false;
        }

        SeriesSection.Write(_buffer[_position..], section);
        _position += ProtocolConstants.SeriesSectionSize;
        stream.CopyTo(_buffer[_position..]);
        _position += stream.Length;
        _remainingSeries--;
        return true;
    }
}

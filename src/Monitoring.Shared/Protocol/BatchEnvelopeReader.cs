namespace Monitoring.Shared.Protocol;

/// <summary>Parses a batch envelope in place. Malformed input yields an <see cref="EnvelopeError"/>, never an exception.</summary>
public ref struct BatchEnvelopeReader
{
    private readonly ReadOnlySpan<byte> _body;
    private int _position;
    private int _remainingSeries;

    private BatchEnvelopeReader(ReadOnlySpan<byte> body, BatchHeader header)
    {
        _body = body;
        Header = header;
        _position = ProtocolConstants.HeaderSize;
        _remainingSeries = header.SeriesCount;
    }

    public BatchHeader Header { get; }

    public readonly bool HasNext => _remainingSeries > 0;

    public static EnvelopeError TryCreate(ReadOnlySpan<byte> body, out BatchEnvelopeReader reader)
    {
        var error = BatchHeader.TryRead(body, out var header);
        reader = error == EnvelopeError.None ? new BatchEnvelopeReader(body, header) : default;
        return error;
    }

    /// <summary>Reads the next section and its stream. The stream is a slice of the body.</summary>
    public EnvelopeError TryReadNext(out SeriesSection section, out ReadOnlySpan<byte> stream)
    {
        stream = default;
        section = default;
        if (_remainingSeries == 0)
        {
            return EnvelopeError.TruncatedSection;
        }

        var error = SeriesSection.TryRead(_body[_position..], out section);
        if (error != EnvelopeError.None)
        {
            return error;
        }

        var streamStart = _position + ProtocolConstants.SeriesSectionSize;
        if (section.StreamLength > _body.Length - streamStart)
        {
            return EnvelopeError.StreamBeyondBody;
        }

        stream = _body.Slice(streamStart, section.StreamLength);
        _position = streamStart + section.StreamLength;
        _remainingSeries--;
        return EnvelopeError.None;
    }

    /// <summary>Call after the last section: rejects bytes left over past the final stream.</summary>
    public readonly EnvelopeError Finish() =>
        _remainingSeries == 0 && _position == _body.Length ? EnvelopeError.None : EnvelopeError.TrailingBytes;
}

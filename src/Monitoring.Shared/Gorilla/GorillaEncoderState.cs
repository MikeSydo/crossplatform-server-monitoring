namespace Monitoring.Shared.Gorilla;

/// <summary>
/// Encoder state of one stream, kept between appends. A default value is an empty stream, so a new
/// batch starts by resetting it: no state is carried across batches.
/// </summary>
public struct GorillaEncoderState
{
    internal long PreviousTimestamp;
    internal long PreviousDelta;
    internal ulong PreviousValueBits;
    internal byte Leading;
    internal byte Trailing;
    internal bool HasWindow;

    /// <summary>Number of knots appended so far.</summary>
    public int Count { get; internal set; }

    public int BitPosition { get; internal set; }

    /// <summary>Stream length in bytes, the last byte padded with zero bits.</summary>
    public readonly int ByteLength => (BitPosition + 7) >> 3;
}

public enum GorillaEncodeStatus
{
    Ok = 0,

    /// <summary>The knot does not fit. Nothing was written, so the caller can retry with a larger buffer.</summary>
    BufferFull,

    /// <summary>The timestamp delta-of-delta does not fit 32 bits. Nothing was written.</summary>
    DeltaOutOfRange,
}

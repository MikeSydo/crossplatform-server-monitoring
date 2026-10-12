using Monitoring.Shared.Bits;
using Monitoring.Shared.Metrics;

namespace Monitoring.Shared.Gorilla;

/// <summary>
/// Reads a Gorilla stream of a known knot count. Truncated or malformed input makes a read return
/// false, never throw. After a failed read the decoder must not be used again.
/// </summary>
public ref struct GorillaDecoder
{
    private BitReader _reader;
    private int _remaining;
    private bool _first;
    private long _previousTimestamp;
    private long _previousDelta;
    private ulong _previousValueBits;
    private int _leading;
    private int _trailing;
    private bool _hasWindow;

    public GorillaDecoder(ReadOnlySpan<byte> stream, int knotCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(knotCount);
        _reader = new BitReader(stream);
        _remaining = knotCount;
        _first = true;
    }

    public readonly int Remaining => _remaining;

    /// <summary>Decodes exactly <c>destination.Length</c> knots and checks that only zero padding follows.</summary>
    public static bool TryDecode(ReadOnlySpan<byte> stream, Span<MetricPoint> destination)
    {
        var decoder = new GorillaDecoder(stream, destination.Length);
        for (var i = 0; i < destination.Length; i++)
        {
            if (!decoder.TryReadNext(out destination[i]))
            {
                return false;
            }
        }

        return decoder.TryFinish();
    }

    public bool TryReadNext(out MetricPoint knot)
    {
        knot = default;
        if (_remaining == 0)
        {
            return false;
        }

        if (_first)
        {
            if (!_reader.TryReadBits(64, out var timestampBits) || !_reader.TryReadBits(64, out _previousValueBits))
            {
                return false;
            }

            _previousTimestamp = (long)timestampBits;
            _first = false;
        }
        else if (!TryReadTimestamp() || !TryReadValue())
        {
            return false;
        }

        _remaining--;
        knot = new MetricPoint(_previousTimestamp, BitConverter.UInt64BitsToDouble(_previousValueBits));
        return true;
    }

    /// <summary>True when every knot was read and the rest of the stream is less than a byte of zero padding.</summary>
    public bool TryFinish()
    {
        if (_remaining != 0 || _reader.RemainingBits >= 8)
        {
            return false;
        }

        return _reader.RemainingBits == 0 || (_reader.TryReadBits(_reader.RemainingBits, out var padding) && padding == 0);
    }

    private bool TryReadTimestamp()
    {
        var ones = 0;
        while (ones < 4)
        {
            if (!_reader.TryReadBit(out var bit))
            {
                return false;
            }

            if (!bit)
            {
                break;
            }

            ones++;
        }

        long deltaOfDelta = 0;
        if (ones > 0)
        {
            var (bits, offset) = ones switch
            {
                1 => (7, 63),
                2 => (9, 255),
                3 => (12, 2047),
                _ => (32, 0),
            };

            if (!_reader.TryReadBits(bits, out var payload))
            {
                return false;
            }

            deltaOfDelta = ones == 4 ? (int)(uint)payload : (long)payload - offset;
        }

        var delta = (Int128)_previousDelta + deltaOfDelta;
        var timestamp = _previousTimestamp + delta;
        if (delta < long.MinValue || delta > long.MaxValue || timestamp < long.MinValue || timestamp > long.MaxValue)
        {
            return false;
        }

        _previousDelta = (long)delta;
        _previousTimestamp = (long)timestamp;
        return true;
    }

    private bool TryReadValue()
    {
        if (!_reader.TryReadBit(out var changed))
        {
            return false;
        }

        if (!changed)
        {
            return true;
        }

        if (!_reader.TryReadBit(out var newWindow))
        {
            return false;
        }

        if (newWindow)
        {
            if (!_reader.TryReadBits(11, out var header))
            {
                return false;
            }

            var leading = (int)(header >> 6);
            var length = (int)(header & 63);
            length = length == 0 ? 64 : length;
            if (leading + length > 64)
            {
                return false;
            }

            _leading = leading;
            _trailing = 64 - leading - length;
            _hasWindow = true;
        }
        else if (!_hasWindow)
        {
            return false;
        }

        if (!_reader.TryReadBits(64 - _leading - _trailing, out var meaningful))
        {
            return false;
        }

        _previousValueBits ^= meaningful << _trailing;
        return true;
    }
}

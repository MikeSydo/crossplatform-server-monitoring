namespace Monitoring.Shared.Bits;

/// <summary>
/// Writes bits most significant first into a caller-owned buffer. Bits are ORed in, so the buffer
/// must be zero from the starting bit position on.
/// </summary>
public ref struct BitWriter
{
    private readonly Span<byte> _buffer;
    private int _bitPosition;

    public BitWriter(Span<byte> buffer, int bitPosition = 0)
    {
        if (buffer.Length > int.MaxValue / 8)
        {
            throw new ArgumentException("The buffer is too large to address in bits.", nameof(buffer));
        }

        if ((uint)bitPosition > (uint)(buffer.Length * 8))
        {
            throw new ArgumentOutOfRangeException(nameof(bitPosition));
        }

        _buffer = buffer;
        _bitPosition = bitPosition;
    }

    public readonly int BitPosition => _bitPosition;

    /// <summary>Bytes touched so far, the last one padded with zero bits.</summary>
    public readonly int ByteLength => (_bitPosition + 7) >> 3;

    public readonly int RemainingBits => _buffer.Length * 8 - _bitPosition;

    /// <summary>Writes the low <paramref name="count"/> bits of <paramref name="value"/>. Writes nothing and returns false when they do not fit.</summary>
    public bool TryWriteBits(ulong value, int count)
    {
        if (count is < 1 or > 64)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        if (count > RemainingBits)
        {
            return false;
        }

        var remaining = count;
        while (remaining > 0)
        {
            var free = 8 - (_bitPosition & 7);
            var take = Math.Min(free, remaining);
            var chunk = (value >> (remaining - take)) & ((1UL << take) - 1);
            _buffer[_bitPosition >> 3] |= (byte)(chunk << (free - take));
            _bitPosition += take;
            remaining -= take;
        }

        return true;
    }
}

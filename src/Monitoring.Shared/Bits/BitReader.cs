namespace Monitoring.Shared.Bits;

/// <summary>Reads bits most significant first. Reading past the end returns false, never throws.</summary>
public ref struct BitReader
{
    private readonly ReadOnlySpan<byte> _buffer;
    private int _bitPosition;

    public BitReader(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length > int.MaxValue / 8)
        {
            throw new ArgumentException("The buffer is too large to address in bits.", nameof(buffer));
        }

        _buffer = buffer;
        _bitPosition = 0;
    }

    public readonly int BitPosition => _bitPosition;

    public readonly int RemainingBits => _buffer.Length * 8 - _bitPosition;

    /// <summary>Reads <paramref name="count"/> bits into the low bits of <paramref name="value"/>. Consumes nothing and returns false when fewer remain.</summary>
    public bool TryReadBits(int count, out ulong value)
    {
        if (count is < 1 or > 64)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        value = 0;
        if (count > RemainingBits)
        {
            return false;
        }

        var remaining = count;
        while (remaining > 0)
        {
            var available = 8 - (_bitPosition & 7);
            var take = Math.Min(available, remaining);
            var chunk = ((uint)_buffer[_bitPosition >> 3] >> (available - take)) & ((1u << take) - 1);
            value = (value << take) | chunk;
            _bitPosition += take;
            remaining -= take;
        }

        return true;
    }

    public bool TryReadBit(out bool bit)
    {
        var read = TryReadBits(1, out var value);
        bit = value != 0;
        return read;
    }
}

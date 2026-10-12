using System.Numerics;
using Monitoring.Shared.Bits;
using Monitoring.Shared.Metrics;

namespace Monitoring.Shared.Gorilla;

/// <summary>
/// Appends knots to a Gorilla stream (TELEMETRY_PIPELINE.md section 5). The buffer must be zero
/// past the bytes already written.
/// </summary>
public static class GorillaEncoder
{
    public const int FirstKnotBits = 128;

    /// <summary>Worst case for a knot after the first: 36 timestamp bits and 77 value bits.</summary>
    public const int MaxKnotBits = 113;

    public static GorillaEncodeStatus TryAppend(ref GorillaEncoderState state, Span<byte> buffer, in MetricPoint knot)
    {
        var writer = new BitWriter(buffer, state.BitPosition);
        var valueBits = BitConverter.DoubleToUInt64Bits(knot.Value);

        if (state.Count == 0)
        {
            if (writer.RemainingBits < FirstKnotBits)
            {
                return GorillaEncodeStatus.BufferFull;
            }

            writer.TryWriteBits((ulong)knot.Timestamp, 64);
            writer.TryWriteBits(valueBits, 64);
            state.PreviousDelta = 0;
        }
        else
        {
            // 128-bit arithmetic keeps the subtraction exact for any pair of 64-bit timestamps.
            var deltaOfDelta = (Int128)knot.Timestamp - state.PreviousTimestamp - state.PreviousDelta;
            if (deltaOfDelta < int.MinValue || deltaOfDelta > int.MaxValue)
            {
                return GorillaEncodeStatus.DeltaOutOfRange;
            }

            var d = (int)deltaOfDelta;
            var (timestampCode, timestampBits) = EncodeDeltaOfDelta(d);

            var xor = valueBits ^ state.PreviousValueBits;
            var leading = (byte)Math.Min(BitOperations.LeadingZeroCount(xor), 31);
            var trailing = (byte)BitOperations.TrailingZeroCount(xor);
            var reuse = xor != 0 && state.HasWindow && leading >= state.Leading && trailing >= state.Trailing;
            var meaningful = reuse ? 64 - state.Leading - state.Trailing : 64 - leading - trailing;
            var valueBitCount = xor == 0 ? 1 : reuse ? 2 + meaningful : 13 + meaningful;

            if (writer.RemainingBits < timestampBits + valueBitCount)
            {
                return GorillaEncodeStatus.BufferFull;
            }

            writer.TryWriteBits(timestampCode, timestampBits);
            if (xor == 0)
            {
                writer.TryWriteBits(0, 1);
            }
            else if (reuse)
            {
                writer.TryWriteBits(0b10, 2);
                writer.TryWriteBits(xor >> state.Trailing, meaningful);
            }
            else
            {
                // Control 11, 5 bits of leading zeros, 6 bits of length (64 is stored as 0).
                writer.TryWriteBits((0b11UL << 11) | ((ulong)leading << 6) | ((ulong)meaningful & 63), 13);
                writer.TryWriteBits(xor >> trailing, meaningful);
                state.Leading = leading;
                state.Trailing = trailing;
                state.HasWindow = true;
            }

            state.PreviousDelta += d;
        }

        state.PreviousTimestamp = knot.Timestamp;
        state.PreviousValueBits = valueBits;
        state.BitPosition = writer.BitPosition;
        state.Count++;
        return GorillaEncodeStatus.Ok;
    }

    // Prefix and payload in one code. Payloads of the three short classes are offset-binary (D minus the range minimum).
    private static (ulong Code, int Bits) EncodeDeltaOfDelta(int d) => d switch
    {
        0 => (0, 1),
        >= -63 and <= 64 => ((0b10UL << 7) | (uint)(d + 63), 9),
        >= -255 and <= 256 => ((0b110UL << 9) | (uint)(d + 255), 12),
        >= -2047 and <= 2048 => ((0b1110UL << 12) | (uint)(d + 2047), 16),
        _ => ((0b1111UL << 32) | (uint)d, 36),
    };
}

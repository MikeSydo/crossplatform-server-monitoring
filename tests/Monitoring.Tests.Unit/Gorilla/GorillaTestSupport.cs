using Monitoring.Shared.Gorilla;
using Monitoring.Shared.Metrics;

namespace Monitoring.Tests.Unit.Gorilla;

internal static class GorillaTestSupport
{
    public const long Start = 1_760_000_000;

    public static byte[] Encode(ReadOnlySpan<MetricPoint> knots) => Encode(knots, out _);

    public static byte[] Encode(ReadOnlySpan<MetricPoint> knots, out int bits)
    {
        var buffer = new byte[(GorillaEncoder.FirstKnotBits + knots.Length * GorillaEncoder.MaxKnotBits) / 8 + 1];
        var state = default(GorillaEncoderState);
        foreach (var knot in knots)
        {
            Assert.Equal(GorillaEncodeStatus.Ok, GorillaEncoder.TryAppend(ref state, buffer, knot));
        }

        Assert.Equal(knots.Length, state.Count);
        bits = state.BitPosition;
        return buffer[..state.ByteLength];
    }

    /// <summary>Encodes, decodes, and compares bit for bit, so NaN payloads and the sign of zero count.</summary>
    public static int AssertRoundTrip(params MetricPoint[] knots)
    {
        var stream = Encode(knots, out var bits);
        var decoded = new MetricPoint[knots.Length];
        Assert.True(GorillaDecoder.TryDecode(stream, decoded));
        for (var i = 0; i < knots.Length; i++)
        {
            Assert.Equal(knots[i].Timestamp, decoded[i].Timestamp);
            Assert.Equal(BitConverter.DoubleToUInt64Bits(knots[i].Value), BitConverter.DoubleToUInt64Bits(decoded[i].Value));
        }

        return bits;
    }

    public static double FromBits(ulong bits) => BitConverter.UInt64BitsToDouble(bits);
}

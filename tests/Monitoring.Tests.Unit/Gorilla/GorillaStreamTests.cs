using Monitoring.Shared.Bits;
using Monitoring.Shared.Gorilla;
using Monitoring.Shared.Metrics;
using static Monitoring.Tests.Unit.Gorilla.GorillaTestSupport;

namespace Monitoring.Tests.Unit.Gorilla;

public class GorillaStreamTests
{
    private static MetricPoint[] RandomKnots(int seed, int count)
    {
        var random = new Random(seed);
        var knots = new MetricPoint[count];
        var timestamp = Start + random.Next(1000);
        var value = 50.0;
        for (var i = 0; i < count; i++)
        {
            timestamp += random.Next(8) switch
            {
                0 => random.Next(-63, 65),
                1 => random.Next(-255, 257),
                2 => random.Next(-2047, 2049),
                3 => random.Next(-5_000_000, 5_000_000),
                _ => 1,
            };
            value = random.Next(8) switch
            {
                0 => value,
                1 => value + 0.25,
                2 => Math.Round(random.NextDouble() * 100, 2),
                3 => BitConverter.Int64BitsToDouble(random.NextInt64(long.MinValue, long.MaxValue)),
                4 => -value,
                _ => value + random.Next(-3, 4),
            };
            knots[i] = new MetricPoint(timestamp, value);
        }

        return knots;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void RandomKnots_RoundTrip(int seed)
    {
        AssertRoundTrip(RandomKnots(seed, 500));
    }

    [Fact]
    public void ZeroKnots_IsAnEmptyStream()
    {
        Assert.True(GorillaDecoder.TryDecode([], []));
        Assert.False(GorillaDecoder.TryDecode([0], []));
    }

    [Fact]
    public void StreamIsSelfContained_TheSameKnotsAlwaysGiveTheSameBytes()
    {
        var knots = RandomKnots(11, 40);
        var first = Encode(knots);

        // A default state is all a new batch needs, whatever was encoded before.
        Encode(RandomKnots(12, 40));
        var second = Encode(knots);

        Assert.Equal(first, second);
    }

    [Fact]
    public void TruncatedStream_IsRejectedAtEveryLength()
    {
        var knots = RandomKnots(21, 60);
        var stream = Encode(knots);
        var decoded = new MetricPoint[knots.Length];

        for (var length = 0; length < stream.Length; length++)
        {
            Assert.False(GorillaDecoder.TryDecode(stream.AsSpan(0, length), decoded), $"Accepted a stream cut to {length} bytes.");
        }

        Assert.True(GorillaDecoder.TryDecode(stream, decoded));
    }

    [Fact]
    public void TrailingByte_IsRejected()
    {
        var knots = RandomKnots(22, 20);
        byte[] stream = [.. Encode(knots), 0];

        Assert.False(GorillaDecoder.TryDecode(stream, new MetricPoint[knots.Length]));
    }

    [Fact]
    public void NonZeroPadding_IsRejected()
    {
        // 128 + 9 + 1 bits: six padding bits in the last byte.
        var stream = Encode([new MetricPoint(Start, 1), new MetricPoint(Start + 1, 1)], out var bits);
        Assert.Equal(138, bits);
        stream[^1] |= 1;

        Assert.False(GorillaDecoder.TryDecode(stream, new MetricPoint[2]));
    }

    [Fact]
    public void FewerKnotsThanEncoded_IsRejected()
    {
        // The last knot takes far more than the seven bits that padding may leave unread.
        MetricPoint[] knots = [.. RandomKnots(23, 50), new MetricPoint(Start + 900_000_000, 123.456)];
        var stream = Encode(knots);

        Assert.False(GorillaDecoder.TryDecode(stream, new MetricPoint[knots.Length - 1]));
    }

    [Fact]
    public void MoreKnotsThanTheStreamHolds_IsRejected()
    {
        var knots = RandomKnots(24, 50);
        var stream = Encode(knots);

        // Up to seven padding bits read as at most three more two-bit knots, never as forty.
        Assert.False(GorillaDecoder.TryDecode(stream, new MetricPoint[knots.Length + 40]));
    }

    [Fact]
    public void ReadBeyondTheKnotCount_ReturnsFalse()
    {
        var stream = Encode([new MetricPoint(Start, 1), new MetricPoint(Start + 1, 2)]);
        var decoder = new GorillaDecoder(stream, 2);

        Assert.True(decoder.TryReadNext(out var first));
        Assert.Equal(1, decoder.Remaining);
        Assert.True(decoder.TryReadNext(out var second));
        Assert.Equal(new MetricPoint(Start, 1), first);
        Assert.Equal(new MetricPoint(Start + 1, 2), second);
        Assert.False(decoder.TryReadNext(out _));
        Assert.True(decoder.TryFinish());
    }

    // Hand-written second knots that no encoder produces.
    private static byte[] WithSecondKnot(long firstTimestamp, Action<BitWriterProxy> write)
    {
        var buffer = new byte[40];
        var proxy = new BitWriterProxy(buffer);
        proxy.Write((ulong)firstTimestamp, 64);
        proxy.Write(BitConverter.DoubleToUInt64Bits(1.0), 64);
        write(proxy);
        return buffer[..proxy.ByteLength];
    }

    [Fact]
    public void WindowReuseBeforeAnyWindow_IsRejected()
    {
        var stream = WithSecondKnot(Start, w =>
        {
            w.Write(0, 1);          // delta-of-delta 0
            w.Write(0b10, 2);       // reuse the previous window, but none exists
            w.Write(0xFF, 8);
        });

        Assert.False(GorillaDecoder.TryDecode(stream, new MetricPoint[2]));
    }

    [Fact]
    public void WindowLongerThanSixtyFourBits_IsRejected()
    {
        var stream = WithSecondKnot(Start, w =>
        {
            w.Write(0, 1);
            w.Write(0b11, 2);
            w.Write(31, 5);         // leading zeros
            w.Write(40, 6);         // length: 31 + 40 > 64
            w.Write(0, 40);
        });

        Assert.False(GorillaDecoder.TryDecode(stream, new MetricPoint[2]));
    }

    [Theory]
    [InlineData(long.MaxValue, 64 + 63)]   // delta-of-delta +64
    [InlineData(long.MinValue, 0)]         // delta-of-delta -63
    public void TimestampOverflow_IsRejected(long firstTimestamp, int payload)
    {
        var stream = WithSecondKnot(firstTimestamp, w =>
        {
            w.Write(0b10, 2);
            w.Write((ulong)payload, 7);
            w.Write(0, 1);
        });

        Assert.False(GorillaDecoder.TryDecode(stream, new MetricPoint[2]));
    }

    [Fact]
    public void FirstKnot_NeedsSixteenBytes()
    {
        var state = default(GorillaEncoderState);

        Assert.Equal(GorillaEncodeStatus.BufferFull, GorillaEncoder.TryAppend(ref state, new byte[15], new MetricPoint(Start, 1)));
        Assert.Equal(0, state.Count);
        Assert.Equal(0, state.BitPosition);
    }

    [Fact]
    public void FullBuffer_RefusesTheKnot_AndTheStreamContinuesInALargerBuffer()
    {
        var knots = RandomKnots(31, 30);
        var small = new byte[24];
        var state = default(GorillaEncoderState);
        var appended = 0;
        while (GorillaEncoder.TryAppend(ref state, small, knots[appended]) == GorillaEncodeStatus.Ok)
        {
            appended++;
        }

        Assert.InRange(appended, 1, knots.Length - 1);
        var stateBefore = state;
        var bytesBefore = small.ToArray();

        Assert.Equal(GorillaEncodeStatus.BufferFull, GorillaEncoder.TryAppend(ref state, small, knots[appended]));
        Assert.Equal(stateBefore.BitPosition, state.BitPosition);
        Assert.Equal(stateBefore.Count, state.Count);
        Assert.Equal(bytesBefore, small);

        var large = new byte[1024];
        small.AsSpan(0, state.ByteLength).CopyTo(large);
        for (var i = appended; i < knots.Length; i++)
        {
            Assert.Equal(GorillaEncodeStatus.Ok, GorillaEncoder.TryAppend(ref state, large, knots[i]));
        }

        Assert.Equal(Encode(knots), large[..state.ByteLength]);
    }

    /// <summary>Lets a lambda write bits: a ref struct cannot be captured.</summary>
    private sealed class BitWriterProxy(byte[] buffer)
    {
        private int _bitPosition;

        public int ByteLength => (_bitPosition + 7) >> 3;

        public void Write(ulong value, int count)
        {
            var writer = new BitWriter(buffer, _bitPosition);
            Assert.True(writer.TryWriteBits(value, count));
            _bitPosition = writer.BitPosition;
        }
    }
}

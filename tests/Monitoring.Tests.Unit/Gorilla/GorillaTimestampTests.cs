using System.Buffers.Binary;
using Monitoring.Shared.Gorilla;
using Monitoring.Shared.Metrics;
using static Monitoring.Tests.Unit.Gorilla.GorillaTestSupport;

namespace Monitoring.Tests.Unit.Gorilla;

public class GorillaTimestampTests
{
    [Fact]
    public void SingleKnot_IsSixteenBytes_TimestampThenValue()
    {
        var knot = new MetricPoint(Start, 45.25);

        var stream = Encode([knot], out var bits);

        Assert.Equal(128, bits);
        Assert.Equal(16, stream.Length);
        Assert.Equal(Start, BinaryPrimitives.ReadInt64BigEndian(stream));
        Assert.Equal(45.25, BinaryPrimitives.ReadDoubleBigEndian(stream.AsSpan(8)));
        AssertRoundTrip(knot);
    }

    [Theory]
    [InlineData(long.MinValue)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(long.MaxValue)]
    public void FirstTimestamp_IsStoredInFull(long timestamp)
    {
        AssertRoundTrip(new MetricPoint(timestamp, 1));
    }

    [Fact]
    public void ConstantInterval_CostsOneBitPerTimestamp()
    {
        var knots = Enumerable.Range(0, 100).Select(i => new MetricPoint(Start + i, 7.5)).ToArray();

        var bits = AssertRoundTrip(knots);

        // First knot, then delta 1 against 0 (9 bits) and 98 zero delta-of-deltas, each with a 1-bit unchanged value.
        Assert.Equal(128 + (9 + 1) + 98 * (1 + 1), bits);
    }

    // The third knot has delta-of-delta D against a first delta of 60 (itself a 9-bit code).
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 9)]
    [InlineData(-1, 9)]
    [InlineData(-63, 9)]
    [InlineData(64, 9)]
    [InlineData(-64, 12)]
    [InlineData(65, 12)]
    [InlineData(-255, 12)]
    [InlineData(256, 12)]
    [InlineData(-256, 16)]
    [InlineData(257, 16)]
    [InlineData(-2047, 16)]
    [InlineData(2048, 16)]
    [InlineData(-2048, 36)]
    [InlineData(2049, 36)]
    [InlineData(int.MinValue, 36)]
    [InlineData(int.MaxValue, 36)]
    public void DeltaOfDelta_UsesTheSmallestPrefixClass(int deltaOfDelta, int expectedBits)
    {
        var knots = new[]
        {
            new MetricPoint(Start, 3),
            new MetricPoint(Start + 60, 3),
            new MetricPoint(Start + 60 + 60 + deltaOfDelta, 3),
        };

        var bits = AssertRoundTrip(knots);

        Assert.Equal(128 + (9 + 1) + (expectedBits + 1), bits);
    }

    [Fact]
    public void GapAfterARestart_UsesTheWideClassAndRecovers()
    {
        const long month = 30L * 24 * 3600;
        var knots = new[]
        {
            new MetricPoint(Start, 1),
            new MetricPoint(Start + 1, 1),
            new MetricPoint(Start + 2, 1),
            new MetricPoint(Start + 2 + month, 1),
            new MetricPoint(Start + 3 + month, 1),
            new MetricPoint(Start + 4 + month, 1),
        };

        var bits = AssertRoundTrip(knots);

        Assert.Equal(128 + (9 + 1) + (1 + 1) + (36 + 1) + (36 + 1) + (1 + 1), bits);
    }

    [Fact]
    public void RepeatedAndDecreasingTimestamps_RoundTrip()
    {
        AssertRoundTrip(
            new MetricPoint(Start, 1),
            new MetricPoint(Start, 1),
            new MetricPoint(Start + 5, 2),
            new MetricPoint(Start + 3, 2),
            new MetricPoint(Start - 4000, 3),
            new MetricPoint(-10, 4),
            new MetricPoint(-20, 4));
    }

    [Theory]
    [InlineData(Start, Start + (1L << 31))]
    [InlineData(Start, Start - (1L << 31) - 1)]
    [InlineData(long.MinValue, long.MaxValue)]
    [InlineData(long.MaxValue, long.MinValue)]
    public void DeltaOfDeltaBeyond32Bits_IsRefusedAndLeavesTheStreamUntouched(long first, long second)
    {
        var buffer = new byte[64];
        var state = default(GorillaEncoderState);
        Assert.Equal(GorillaEncodeStatus.Ok, GorillaEncoder.TryAppend(ref state, buffer, new MetricPoint(first, 1)));
        var before = buffer.ToArray();

        var status = GorillaEncoder.TryAppend(ref state, buffer, new MetricPoint(second, 2));

        Assert.Equal(GorillaEncodeStatus.DeltaOutOfRange, status);
        Assert.Equal(1, state.Count);
        Assert.Equal(128, state.BitPosition);
        Assert.Equal(before, buffer);
    }
}

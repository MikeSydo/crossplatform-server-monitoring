using Monitoring.Shared.Gorilla;
using Monitoring.Shared.Metrics;
using static Monitoring.Tests.Unit.Gorilla.GorillaTestSupport;

namespace Monitoring.Tests.Unit.Gorilla;

public class GorillaValueTests
{
    // Knots one second apart: 9 timestamp bits for the second knot, 1 for each later one.
    private static MetricPoint[] Series(params double[] values) =>
        values.Select((value, i) => new MetricPoint(Start + i, value)).ToArray();

    private static int TimestampBits(int knots) => 128 + (knots > 1 ? 9 + (knots - 2) : 0);

    [Fact]
    public void EqualValues_CostOneBitEach()
    {
        var bits = AssertRoundTrip(Series(12.5, 12.5, 12.5, 12.5));

        Assert.Equal(TimestampBits(4) + 3, bits);
    }

    [Fact]
    public void FirstChange_OpensAWindow_AndAChangeInsideItReusesTheWindow()
    {
        const ulong baseBits = 0x4037_0000_0000_0000;
        var window = 0xFFFFUL << 24;   // 24 leading and 24 trailing zeros, 16 meaningful bits
        var inside = 0x0FF0UL << 24;   // 28 leading and 28 trailing zeros: fits the window

        var bits = AssertRoundTrip(Series(FromBits(baseBits), FromBits(baseBits ^ window), FromBits(baseBits ^ window ^ inside)));

        Assert.Equal(TimestampBits(3) + (13 + 16) + (2 + 16), bits);
    }

    [Theory]
    [InlineData(0x0000_FF00_0000_0000UL, 0x0000_00FF_0000_0000UL)] // fewer trailing zeros than the window
    [InlineData(0x0000_00FF_0000_0000UL, 0x0000_FF00_0000_0000UL)] // fewer leading zeros than the window
    public void ChangeOutsideTheWindow_OpensANewWindow(ulong firstXor, ulong secondXor)
    {
        const ulong baseBits = 0x4037_0000_0000_0000;

        var bits = AssertRoundTrip(Series(FromBits(baseBits), FromBits(baseBits ^ firstXor), FromBits(baseBits ^ firstXor ^ secondXor)));

        Assert.Equal(TimestampBits(3) + (13 + 8) + (13 + 8), bits);
    }

    [Fact]
    public void UnchangedValue_KeepsTheWindowForTheNextChange()
    {
        const ulong baseBits = 0x4037_0000_0000_0000;
        var window = 0xFFFFUL << 24;
        var changed = FromBits(baseBits ^ window);

        var bits = AssertRoundTrip(Series(FromBits(baseBits), changed, changed, FromBits(baseBits)));

        Assert.Equal(TimestampBits(4) + (13 + 16) + 1 + (2 + 16), bits);
    }

    [Theory]
    [InlineData(1UL, 33)]                       // 63 leading zeros, capped at 31
    [InlineData(1UL << 20, 13)]                 // 43 leading zeros, capped at 31, 20 trailing
    [InlineData(1UL << 31, 2)]                  // 32 leading zeros, capped at 31, 31 trailing
    [InlineData(1UL << 32, 1)]                  // exactly 31 leading zeros
    public void LeadingZerosAboveThirtyOne_AreCapped(ulong xor, int expectedMeaningful)
    {
        const ulong baseBits = 0x4037_0000_0000_0000;

        var bits = AssertRoundTrip(Series(FromBits(baseBits), FromBits(baseBits ^ xor)));

        Assert.Equal(TimestampBits(2) + 13 + expectedMeaningful, bits);
    }

    [Fact]
    public void AllSixtyFourBitsMeaningful_IsTheWorstCaseOfSeventySevenBits()
    {
        const ulong baseBits = 0x4037_0000_0000_0000;

        var bits = AssertRoundTrip(Series(FromBits(baseBits), FromBits(baseBits ^ 0x8000_0000_0000_0001UL)));

        Assert.Equal(TimestampBits(2) + 77, bits);
    }

    [Fact]
    public void WorstCaseKnot_TakesMaxKnotBits()
    {
        var bits = AssertRoundTrip(
            new MetricPoint(Start, FromBits(0)),
            new MetricPoint(Start + 100_000, FromBits(0x8000_0000_0000_0001UL)));

        Assert.Equal(GorillaEncoder.FirstKnotBits + GorillaEncoder.MaxKnotBits, bits);
    }

    [Fact]
    public void SignChange_RoundTrips()
    {
        AssertRoundTrip(Series(1.5, -1.5, 1.5, -0.25, 1e10, -1e10));
    }

    [Fact]
    public void PositiveAndNegativeZero_StayDistinct()
    {
        var bits = AssertRoundTrip(Series(0.0, -0.0, 0.0, 0.0, -0.0));

        // Only the sign bit differs: a 1-bit window opened once and reused.
        Assert.Equal(TimestampBits(5) + (13 + 1) + (2 + 1) + 1 + (2 + 1), bits);
    }

    [Fact]
    public void NaNAndInfinities_RoundTripBitForBit()
    {
        AssertRoundTrip(Series(
            1.0,
            double.NaN,
            double.NaN,
            double.PositiveInfinity,
            double.NegativeInfinity,
            FromBits(0x7FF0_0000_0000_0001),
            FromBits(0xFFF8_0000_DEAD_BEEF),
            0.0));
    }

    [Fact]
    public void VerySmallAndVeryLargeValues_RoundTrip()
    {
        AssertRoundTrip(Series(
            double.Epsilon,
            -double.Epsilon,
            double.MaxValue,
            double.MinValue,
            1e-300,
            1e300,
            2.2250738585072014e-308,
            Math.PI,
            100.0 / 3));
    }
}

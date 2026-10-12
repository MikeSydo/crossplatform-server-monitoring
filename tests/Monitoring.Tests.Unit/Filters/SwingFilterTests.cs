using Monitoring.Shared.Filters;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;
using static Monitoring.Tests.Unit.Filters.FilterTestSupport;

namespace Monitoring.Tests.Unit.Filters;

public class SwingFilterTests
{
    [Fact]
    public void FirstSample_IsEmittedUnchanged()
    {
        var filter = new SwingFilter(1f);

        Assert.True(filter.TryAdd(new MetricPoint(Start, 12.75), out var knot));

        Assert.Equal(new MetricPoint(Start, 12.75), knot);
        Assert.Equal(AlgorithmId.Swing, filter.Algorithm);
        Assert.Equal(1f, filter.Epsilon);
    }

    [Fact]
    public void ConstantTrace_IsTwoKnotsWithTheExactValue()
    {
        // Neither the value nor the epsilon is exact in binary. The closing knot must still repeat the value
        // bit for bit, so that Gorilla codes it in one bit.
        var trace = Build(400, _ => 62.37);

        var knots = Run(new SwingFilter(0.1f), trace);

        Assert.Equal([trace[0], trace[^1]], knots);
    }

    [Fact]
    public void StraightLine_IsTwoKnots()
    {
        var trace = Trace("growth");

        var knots = Run(new SwingFilter(0.01f), trace);

        Assert.Equal(2, knots.Count);
        Assert.Equal(trace[0], knots[0]);
        Assert.Equal(trace[^1].Timestamp, knots[1].Timestamp);
        Assert.Equal(trace[^1].Value, knots[1].Value, 9);
    }

    [Fact]
    public void Step_ClosesTheSegmentAtTheSampleBeforeIt()
    {
        var trace = Trace("step", 100);
        var filter = new SwingFilter(1f);
        var emittedAt = new List<(int Index, MetricPoint Knot)>();
        for (var i = 0; i < trace.Length; i++)
        {
            if (filter.TryAdd(trace[i], out var knot))
            {
                emittedAt.Add((i, knot));
            }
        }

        // The step sample at index 50 cannot share a line with the flat part, so a knot closes the flat part at
        // index 49. The one-second rise cannot share a line with the upper flat part either, so it ends at index 50.
        Assert.Equal(3, emittedAt.Count);
        Assert.Equal(50, emittedAt[1].Index);
        Assert.Equal(new MetricPoint(trace[49].Timestamp, 10), emittedAt[1].Knot);
        Assert.Equal(51, emittedAt[2].Index);
        Assert.Equal(new MetricPoint(trace[50].Timestamp, 35), emittedAt[2].Knot);
    }

    [Fact]
    public void KnotValues_LieOnTheFittedLine_NotOnRawSamples()
    {
        // A zigzag inside the band: one segment, and its end is the middle of the band, not the last sample.
        var trace = Build(21, i => i % 2 == 0 ? 10.0 : 10.8);

        var knots = Run(new SwingFilter(1f), trace);

        Assert.Equal(2, knots.Count);
        Assert.NotEqual(trace[^1].Value, knots[1].Value);
        Assert.True(MaxError(AlgorithmId.Swing, trace, knots) <= 1);
    }

    [Fact]
    public void Flush_ClosesTheOpenSegment_AndTheNextSegmentStartsFromThatKnot()
    {
        var filter = new SwingFilter(0.5f);
        Assert.True(filter.TryAdd(new MetricPoint(Start, 10), out _));
        Assert.False(filter.TryAdd(new MetricPoint(Start + 1, 11), out _));
        Assert.False(filter.TryAdd(new MetricPoint(Start + 2, 12), out _));

        Assert.True(filter.TryFlush(out var flushed));
        Assert.Equal(Start + 2, flushed.Timestamp);
        Assert.InRange(flushed.Value, 11.5, 12.5);

        // Nothing is open right after a flush.
        Assert.False(filter.TryFlush(out _));

        // The line continues, so the samples after the flush fit one segment that starts at the flushed knot.
        Assert.False(filter.TryAdd(new MetricPoint(Start + 3, 13), out _));
        Assert.False(filter.TryAdd(new MetricPoint(Start + 4, 14), out _));
        Assert.True(filter.TryFlush(out var second));
        Assert.Equal(Start + 4, second.Timestamp);
        Assert.InRange(second.Value, 13.5, 14.5);
    }

    [Fact]
    public void Flush_WithNothingOpen_ReturnsFalse()
    {
        var filter = new SwingFilter(0.5f);
        Assert.False(filter.TryFlush(out _));

        Assert.True(filter.TryAdd(new MetricPoint(Start, 10), out _));

        // The only sample is already a knot.
        Assert.False(filter.TryFlush(out _));
    }

    [Fact]
    public void Reset_StartsANewRunFromTheNextRawSample()
    {
        var filter = new SwingFilter(0.5f);
        filter.TryAdd(new MetricPoint(Start, 10), out _);
        filter.TryAdd(new MetricPoint(Start + 1, 11), out _);

        filter.Reset();

        Assert.False(filter.TryFlush(out _));
        Assert.True(filter.TryAdd(new MetricPoint(Start + 100, 77), out var knot));
        Assert.Equal(new MetricPoint(Start + 100, 77), knot);
    }

    [Fact]
    public void ZeroEpsilon_KeepsCollinearSamplesInOneSegment()
    {
        // Halves and quarters are exact in binary, so the slopes agree to the last bit.
        var trace = Build(50, i => 3 + i * 0.25);

        var knots = Run(new SwingFilter(0f), trace);

        Assert.Equal([trace[0], trace[^1]], knots);
    }

    [Fact]
    public void SampleOutOfOrder_Throws()
    {
        var filter = new SwingFilter(0.5f);
        filter.TryAdd(new MetricPoint(Start, 10), out _);
        filter.TryAdd(new MetricPoint(Start + 5, 10), out _);

        Assert.Throws<ArgumentException>(() => filter.TryAdd(new MetricPoint(Start + 5, 10), out _));
        Assert.Throws<ArgumentException>(() => filter.TryAdd(new MetricPoint(Start + 4, 10), out _));
    }

    [Theory]
    [InlineData(-0.1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void InvalidEpsilon_Throws(float epsilon)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SwingFilter(epsilon));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DeadbandFilter(epsilon));
    }
}

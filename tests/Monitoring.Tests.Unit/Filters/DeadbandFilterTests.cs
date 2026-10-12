using Monitoring.Shared.Filters;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;
using Monitoring.Shared.Reconstruction;
using static Monitoring.Tests.Unit.Filters.FilterTestSupport;

namespace Monitoring.Tests.Unit.Filters;

public class DeadbandFilterTests
{
    [Fact]
    public void Counterexample_StepHoldIsExact_AndLinearInterpolationBreaksEpsilon()
    {
        // TELEMETRY_PIPELINE.md section 3: epsilon 1 and samples 10, 10, 10, 10, 20.
        var trace = new[] { 10.0, 10, 10, 10, 20 }.Select((v, i) => new MetricPoint(i, v)).ToArray();
        var filter = new DeadbandFilter(1f);
        var knots = new List<MetricPoint>();
        foreach (var sample in trace)
        {
            if (filter.TryAdd(sample, out var knot))
            {
                knots.Add(knot);
            }
        }

        Assert.Equal([new MetricPoint(0, 10), new MetricPoint(4, 20)], knots);
        Assert.Equal(AlgorithmId.Deadband, filter.Algorithm);

        Assert.Equal(0.0, MaxError(AlgorithmId.Deadband, trace, knots));
        Assert.Equal(10.0, SignalReconstructor.ValueAt(AlgorithmId.Deadband, knots[0], knots[1], 3));

        // The same knots read as a Swing stream give 17.5 where the sample was 10.
        Assert.Equal(17.5, SignalReconstructor.ValueAt(AlgorithmId.Swing, knots[0], knots[1], 3));
        Assert.Equal(7.5, MaxError(AlgorithmId.Swing, trace, knots));
    }

    [Fact]
    public void Knots_AreRawSamplesThatLeftTheBand()
    {
        var trace = Trace("noise");

        var knots = Run(new DeadbandFilter(2f), trace);

        // Every knot but the closing flush is one of the samples.
        Assert.All(knots.Take(knots.Count - 1), knot => Assert.Contains(knot, trace));
        Assert.True(knots.Count < trace.Length);
    }

    [Fact]
    public void Band_IsMeasuredFromTheLastEmittedValue_NotFromThePreviousSample()
    {
        // Each step is 0.4, below epsilon 1, but the drift from the held value 10 passes 1 at the fourth sample.
        var trace = Build(8, i => 10 + i * 0.4);
        var filter = new DeadbandFilter(1f);
        var emitted = trace.Where(sample => filter.TryAdd(sample, out _)).ToArray();

        Assert.Equal([trace[0], trace[3], trace[6]], emitted);
    }

    [Fact]
    public void DifferenceOfExactlyEpsilon_StaysInsideTheBand()
    {
        var filter = new DeadbandFilter(1f);
        Assert.True(filter.TryAdd(new MetricPoint(0, 10), out _));

        Assert.False(filter.TryAdd(new MetricPoint(1, 11), out _));
        Assert.False(filter.TryAdd(new MetricPoint(2, 9), out _));
        Assert.True(filter.TryAdd(new MetricPoint(3, 11.5), out var knot));
        Assert.Equal(new MetricPoint(3, 11.5), knot);
    }

    [Fact]
    public void Flush_RepeatsTheHeldValueAtTheLatestSample()
    {
        var filter = new DeadbandFilter(1f);
        filter.TryAdd(new MetricPoint(Start, 10), out _);

        // The only sample is already a knot.
        Assert.False(filter.TryFlush(out _));

        filter.TryAdd(new MetricPoint(Start + 1, 10.4), out _);
        filter.TryAdd(new MetricPoint(Start + 2, 10.9), out _);

        Assert.True(filter.TryFlush(out var knot));
        Assert.Equal(new MetricPoint(Start + 2, 10), knot);
        Assert.False(filter.TryFlush(out _));

        // The held value is still 10, so 11.2 leaves the band although it is close to the last sample.
        Assert.True(filter.TryAdd(new MetricPoint(Start + 3, 11.2), out _));
    }

    [Fact]
    public void Reset_StartsANewRun()
    {
        var filter = new DeadbandFilter(5f);
        filter.TryAdd(new MetricPoint(Start, 10), out _);
        filter.TryAdd(new MetricPoint(Start + 1, 11), out _);

        filter.Reset();

        Assert.False(filter.TryFlush(out _));
        Assert.True(filter.TryAdd(new MetricPoint(Start + 50, 10.5), out var knot));
        Assert.Equal(new MetricPoint(Start + 50, 10.5), knot);
    }

    [Fact]
    public void ZeroEpsilon_EmitsEveryChangeAndDropsRepeats()
    {
        var trace = Build(6, i => i < 3 ? 1.5 : 2.5);

        var knots = Run(new DeadbandFilter(0f), trace);

        Assert.Equal([trace[0], trace[3], new MetricPoint(trace[5].Timestamp, 2.5)], knots);
        Assert.Equal(0.0, MaxError(AlgorithmId.Deadband, trace, knots));
    }

    [Fact]
    public void SampleOutOfOrder_Throws()
    {
        var filter = new DeadbandFilter(1f);
        filter.TryAdd(new MetricPoint(Start + 5, 10), out _);

        Assert.Throws<ArgumentException>(() => filter.TryAdd(new MetricPoint(Start + 5, 10), out _));
    }
}

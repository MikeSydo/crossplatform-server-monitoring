using Monitoring.Agent.Mock;
using Monitoring.Agent.Pipeline;
using Monitoring.Shared.Filters;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;
using Monitoring.Tests.Unit.Filters;
using static Monitoring.Tests.Unit.Agent.PipelineTestSupport;

namespace Monitoring.Tests.Unit.Agent;

public class SeriesPipelineTests
{
    private const long Start = FilterTestSupport.Start;

    private static MetricPoint[] At(double value, params int[] offsets) =>
        offsets.Select(offset => new MetricPoint(Start + offset, value)).ToArray();

    private static int[] Range(int from, int to) => Enumerable.Range(from, to - from + 1).ToArray();

    [Theory]
    [InlineData(AlgorithmId.Swing)]
    [InlineData(AlgorithmId.Deadband)]
    public void FlatTrace_GivesKnotsExactlyTMaxApart(AlgorithmId algorithm)
    {
        var trace = FilterTestSupport.Build(600, _ => 62.37);

        var streams = Run(algorithm, 0.1f, trace);

        var run = Assert.Single(Runs(streams));
        var expected = Enumerable.Range(0, 10).Select(i => new MetricPoint(Start + i * 60, 62.37))
            .Append(new MetricPoint(Start + 599, 62.37));
        Assert.Equal(expected, run);

        // One marker at the start, nine anchors, and the closing flush, which is not an anchor.
        Assert.Equal(12, streams.Sum(s => s.Section.KnotCount));
        Assert.Equal(9, streams.Sum(s => s.Section.AnchorCount));
        Assert.All(streams, s => Assert.Equal(0.1f, s.Section.Epsilon));
    }

    [Fact]
    public void SeriesWithoutKnots_IsNotSealed_AndItsRawCountMovesToTheNextStream()
    {
        var trace = FilterTestSupport.Build(600, _ => 62.37);

        var streams = Run(AlgorithmId.Swing, 0.1f, trace, flush: 30);

        // Windows without a knot seal nothing: every anchor stream also counts the 30 samples of the window before it.
        int[] expected = [30, 60, 60, 60, 60, 60, 60, 60, 60, 60, 30];
        Assert.Equal(expected, streams.Select(s => (int)s.Section.RawCount));
        Assert.Equal(600, streams.Sum(s => s.Section.RawCount));
    }

    public static TheoryData<AlgorithmId, string> SpacingCases()
    {
        var data = new TheoryData<AlgorithmId, string>();
        foreach (var algorithm in new[] { AlgorithmId.Swing, AlgorithmId.Deadband, AlgorithmId.Gorilla })
        {
            foreach (var name in FilterTestSupport.TraceNames)
            {
                data.Add(algorithm, name);
            }

            foreach (var kind in MockTraceGenerator.Kinds)
            {
                data.Add(algorithm, $"mock {kind}");
            }
        }

        return data;
    }

    private static MetricPoint[] NamedTrace(string name) => name.StartsWith("mock ", StringComparison.Ordinal)
        ? new MockTraceGenerator(42).Generate(Enum.Parse<MetricKind>(name[5..]), Start, 7200)
        : FilterTestSupport.Trace(name, 2000);

    [Theory]
    [MemberData(nameof(SpacingCases))]
    public void NoTwoKnotsOfARun_AreMoreThanTMaxApart(AlgorithmId algorithm, string traceName)
    {
        var trace = NamedTrace(traceName);

        var runs = Runs(Run(algorithm, 5f, trace));

        Assert.NotEmpty(runs);
        foreach (var run in runs)
        {
            for (var i = 1; i < run.Count; i++)
            {
                Assert.InRange(run[i].Timestamp - run[i - 1].Timestamp, 1, AnchorPolicy.TMaxSeconds);
            }
        }
    }

    [Theory]
    [InlineData(AlgorithmId.Swing)]
    [InlineData(AlgorithmId.Deadband)]
    public void SamplesTwoSecondsApart_AreAnchoredBeforeTheyStepOverTMax(AlgorithmId algorithm)
    {
        // Seconds 0 to 59, then every odd second: no sample lands on second 60.
        var trace = At(10, [.. Range(0, 59), .. Enumerable.Range(0, 100).Select(i => 61 + 2 * i)]);

        var streams = Run(algorithm, 1f, trace);

        var run = Assert.Single(Runs(streams));
        Assert.Equal(new MetricPoint(Start + 59, 10), run[1]);
        Assert.Equal(new MetricPoint(Start + 119, 10), run[2]);
        for (var i = 1; i < run.Count; i++)
        {
            Assert.InRange(run[i].Timestamp - run[i - 1].Timestamp, 1, AnchorPolicy.TMaxSeconds);
        }
    }

    [Fact]
    public void Gap_FlushesAndResetsSwing_AndTheLineIsNotCarriedAcross()
    {
        // The same straight line before and after a 6 s hole. One segment would fit, but a gap is never bridged.
        var trace = Range(0, 9).Concat(Range(15, 24)).Select(i => new MetricPoint(Start + i, i * 0.5)).ToArray();

        var streams = Run(AlgorithmId.Swing, 0.1f, trace);

        MetricPoint[] expected =
        [
            new(Start, 0), new(Start, 0), new(Start + 9, 4.5),
            new(Start + 15, 7.5), new(Start + 15, 7.5), new(Start + 24, 12),
        ];
        var knots = AllKnots(streams);
        Assert.Equal(expected.Select(k => k.Timestamp), knots.Select(k => k.Timestamp));
        Assert.All(expected.Zip(knots), pair => Assert.Equal(pair.First.Value, pair.Second.Value, 9));
        Assert.Equal(0, streams.Sum(s => s.Section.AnchorCount));

        var reconstructed = Reconstruct(AlgorithmId.Swing, streams);
        Assert.Equal(trace.Select(p => p.Timestamp), reconstructed.Select(s => s.Timestamp));
    }

    [Fact]
    public void Gap_MakesDeadbandRepeatTheHeldValue_ThenStartANewRun()
    {
        var trace = At(10, [.. Range(0, 9), .. Range(15, 24)]);

        var streams = Run(AlgorithmId.Deadband, 1f, trace);

        MetricPoint[] expected =
        [
            new(Start, 10), new(Start, 10), new(Start + 9, 10),
            new(Start + 15, 10), new(Start + 15, 10), new(Start + 24, 10),
        ];
        Assert.Equal(expected, AllKnots(streams));
        Assert.Equal(trace.Select(p => p.Timestamp), Reconstruct(AlgorithmId.Deadband, streams).Select(s => s.Timestamp));
    }

    [Fact]
    public void Gap_StartsANewRunForPassThrough()
    {
        var trace = At(3, 0, 1, 2, 8, 9);

        var streams = Run(AlgorithmId.Gorilla, 0f, trace);

        Assert.Equal(At(3, 0, 0, 1, 2, 8, 8, 9), AllKnots(streams));
        Assert.Equal(trace.Select(p => p.Timestamp), Reconstruct(AlgorithmId.Gorilla, streams).Select(s => s.Timestamp));
    }

    [Fact]
    public void GapRightAfterAKnot_NeedsNoClosingKnot()
    {
        var streams = Run(AlgorithmId.Swing, 1f, At(5, 0, 10));

        Assert.Equal(At(5, 0, 0, 10, 10), AllKnots(streams));
    }

    [Theory]
    [InlineData(AlgorithmId.Swing)]
    [InlineData(AlgorithmId.Deadband)]
    public void TwoSecondsBetweenSamples_IsNotAGap(AlgorithmId algorithm)
    {
        var trace = At(10, 0, 1, 2, 4, 5);

        var streams = Run(algorithm, 1f, trace);

        Assert.Equal(At(10, 0, 0, 5), AllKnots(streams));

        // The missed tick is inside the run, so the reconstruction fills it.
        var reconstructed = Reconstruct(algorithm, streams);
        Assert.Equal(Range(0, 5).Select(i => Start + i), reconstructed.Select(s => s.Timestamp));
        Assert.All(reconstructed, sample => Assert.Equal(10, sample.Value));
    }

    [Fact]
    public void SamplesThatCannotBeStored_AreDroppedAndNotCounted()
    {
        using var pipeline = new SeriesPipeline(MetricKind.NetRx, FilterFactory.Create(AlgorithmId.Gorilla, 0f));

        pipeline.Add(new MetricPoint(Start, 1));
        pipeline.Add(new MetricPoint(Start, 2));
        pipeline.Add(new MetricPoint(Start - 1, 2));
        pipeline.Add(new MetricPoint(Start + 1, double.NaN));
        pipeline.Add(new MetricPoint(Start + 1, double.PositiveInfinity));
        pipeline.Add(new MetricPoint(Start + 1, 3));

        var streams = new List<SealedStream>();
        Seal(pipeline, streams);
        var stream = Assert.Single(streams);
        Assert.Equal(MetricKind.NetRx, stream.Section.Kind);
        Assert.Equal(2, stream.Section.RawCount);
        Assert.Equal(At(1, 0, 0).Append(new MetricPoint(Start + 1, 3)), stream.Knots);
    }

    [Fact]
    public void Complete_ClosesTheOpenSegmentOnce()
    {
        using var pipeline = new SeriesPipeline(MetricKind.CpuUsage, FilterFactory.Create(AlgorithmId.Swing, 0.5f));
        foreach (var sample in FilterTestSupport.Build(20, i => i * 2.0))
        {
            pipeline.Add(sample);
        }

        pipeline.Complete();
        pipeline.Complete();

        var streams = new List<SealedStream>();
        Seal(pipeline, streams);
        var knots = Assert.Single(streams).Knots;
        Assert.Equal(3, knots.Length);
        Assert.Equal(Start + 19, knots[2].Timestamp);
        Assert.Equal(38, knots[2].Value, 9);
    }

    [Fact]
    public void OpenSegment_StaysInTheFilterAcrossASeal_AndEveryStreamIsSelfContained()
    {
        var trace = FilterTestSupport.Build(40, i => 5 + i * 0.25);

        var streams = Run(AlgorithmId.Swing, 0.1f, trace, flush: 30);

        // The first stream holds only the run start. The knot that closes the segment travels in the second
        // stream, written in full: 16 bytes, no state from the first stream.
        Assert.Equal(2, streams.Count);
        Assert.Equal(2, streams[0].Section.KnotCount);
        Assert.Equal(30, streams[0].Section.RawCount);
        Assert.Equal(1, streams[1].Section.KnotCount);
        Assert.Equal(10, streams[1].Section.RawCount);
        Assert.Equal(16, streams[1].Section.StreamLength);

        var reconstructed = Reconstruct(AlgorithmId.Swing, streams);
        Assert.Equal(trace.Select(p => p.Timestamp), reconstructed.Select(s => s.Timestamp));
        Assert.All(trace.Zip(reconstructed), pair => Assert.Equal(pair.First.Value, pair.Second.Value, 9));
    }

    [Fact]
    public void StreamLargerThanTheInitialBuffer_GrowsAndStaysIntact()
    {
        var random = new Random(77);
        var trace = FilterTestSupport.Build(1500, _ => random.NextDouble() * 1e6);
        using var pipeline = new SeriesPipeline(MetricKind.NetTx, FilterFactory.Create(AlgorithmId.Gorilla, 0f));
        foreach (var sample in trace)
        {
            pipeline.Add(sample);
        }

        Assert.True(pipeline.Stream.Length > 4096);
        var streams = new List<SealedStream>();
        Seal(pipeline, streams);
        Assert.Equal(trace.Prepend(trace[0]), streams[0].Knots);
        Assert.Equal(1500, streams[0].Section.RawCount);
        Assert.False(pipeline.HasKnots);
        Assert.Equal(0, pipeline.Stream.Length);
    }

    [Theory]
    [InlineData(AlgorithmId.Swing)]
    [InlineData(AlgorithmId.Deadband)]
    [InlineData(AlgorithmId.Gorilla)]
    public void IdenticalInput_GivesIdenticalStreams(AlgorithmId algorithm)
    {
        var trace = new MockTraceGenerator(7).Generate(MetricKind.CpuUsage, Start, 1800);

        var first = Run(algorithm, 0.5f, trace);
        var second = Run(algorithm, 0.5f, trace);

        Assert.Equal(first.Select(s => s.Section), second.Select(s => s.Section));
        Assert.Equal(AllKnots(first), AllKnots(second));
    }

    public static TheoryData<MetricKind, AlgorithmId, float, int> EndToEndCases()
    {
        var data = new TheoryData<MetricKind, AlgorithmId, float, int>();
        foreach (var kind in MockTraceGenerator.Kinds)
        {
            float[] epsilons = kind is MetricKind.NetRx or MetricKind.NetTx ? [100f, 1000f, 50_000f] : [0.05f, 0.5f, 2f];
            foreach (var flush in new[] { 10, 30 })
            {
                foreach (var epsilon in epsilons)
                {
                    data.Add(kind, AlgorithmId.Swing, epsilon, flush);
                    data.Add(kind, AlgorithmId.Deadband, epsilon, flush);
                }

                data.Add(kind, AlgorithmId.Gorilla, 0f, flush);
            }
        }

        return data;
    }

    /// <summary>
    /// The whole source side against the backend's reconstruction: filter, anchors, gaps, Gorilla, a new
    /// stream per flush window, decode, reconstruct, then Y_max &lt;= epsilon on every original sample.
    /// </summary>
    [Theory]
    [MemberData(nameof(EndToEndCases))]
    public void MockTrace_IsReconstructedWithinEpsilon_AtExactlyTheOriginalTimestamps(
        MetricKind kind, AlgorithmId algorithm, float epsilon, int flush)
    {
        var trace = new MockTraceGenerator(42).Generate(kind, Start, 3600);

        var streams = Run(algorithm, epsilon, trace, flush, kind);
        var reconstructed = Reconstruct(algorithm, streams);

        // Gaps are not bridged and nothing is lost: one reconstructed point per original sample.
        Assert.Equal(trace.Select(p => p.Timestamp), reconstructed.Select(s => s.Timestamp));
        Assert.Equal(trace.Length, streams.Sum(s => s.Section.RawCount));

        var error = trace.Zip(reconstructed).Max(pair => Math.Abs(pair.First.Value - pair.Second.Value));
        Assert.True(
            error <= epsilon + FilterTestSupport.Tolerance(algorithm, trace),
            $"Y_max {error:R} exceeds epsilon {epsilon:R} for {algorithm} on {kind} at a {flush} s flush.");

        if (algorithm != AlgorithmId.Gorilla)
        {
            Assert.True(streams.Sum(s => s.Section.KnotCount) < trace.Length, "The filter did not drop any point.");
        }
    }
}

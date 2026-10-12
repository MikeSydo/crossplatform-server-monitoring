using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;
using Monitoring.Shared.Reconstruction;

namespace Monitoring.Tests.Unit.Reconstruction;

public class SignalReconstructorTests
{
    private static List<ReconstructedSample> Expand(AlgorithmId algorithm, MetricPoint? previous, params MetricPoint[] knots)
    {
        var output = new List<ReconstructedSample>();
        Assert.Equal(ReconstructionError.None, SignalReconstructor.TryExpand(algorithm, previous, knots, output));
        return output;
    }

    private static ReconstructedSample Knot(long t, double v) => new(t, v, IsKnot: true);

    private static ReconstructedSample Between(long t, double v) => new(t, v, IsKnot: false);

    [Theory]
    [InlineData(AlgorithmId.Swing)]
    [InlineData(AlgorithmId.Gorilla)]
    public void SwingAndPassThrough_InterpolateLinearly(AlgorithmId algorithm)
    {
        var output = Expand(algorithm, null, new MetricPoint(0, 10), new MetricPoint(4, 20), new MetricPoint(5, 0));

        Assert.Equal(
            [Knot(0, 10), Between(1, 12.5), Between(2, 15), Between(3, 17.5), Knot(4, 20), Knot(5, 0)],
            output);
    }

    [Fact]
    public void Deadband_HoldsThePreviousKnot()
    {
        var output = Expand(AlgorithmId.Deadband, null, new MetricPoint(0, 10), new MetricPoint(4, 20), new MetricPoint(6, 5));

        Assert.Equal(
            [Knot(0, 10), Between(1, 10), Between(2, 10), Between(3, 10), Knot(4, 20), Between(5, 20), Knot(6, 5)],
            output);
    }

    [Fact]
    public void PreviousKnot_JoinsTheStreamToTheEarlierBatch_AndIsNotEmittedAgain()
    {
        var output = Expand(AlgorithmId.Swing, new MetricPoint(100, 1), new MetricPoint(103, 4), new MetricPoint(104, 8));

        Assert.Equal([Between(101, 2), Between(102, 3), Knot(103, 4), Knot(104, 8)], output);
    }

    [Theory]
    [InlineData(AlgorithmId.Swing)]
    [InlineData(AlgorithmId.Deadband)]
    [InlineData(AlgorithmId.Gorilla)]
    public void RunStartMarker_IsNotJoinedToTheKnotBeforeIt_AndIsEmittedOnce(AlgorithmId algorithm)
    {
        var output = Expand(
            algorithm,
            null,
            new MetricPoint(0, 1),
            new MetricPoint(0, 1),
            new MetricPoint(2, 1),
            new MetricPoint(7, 3),
            new MetricPoint(7, 3),
            new MetricPoint(9, 3));

        Assert.Equal([Knot(0, 1), Between(1, 1), Knot(2, 1), Knot(7, 3), Between(8, 3), Knot(9, 3)], output);
    }

    [Fact]
    public void RunStartMarker_AtTheStartOfAStream_IsNotJoinedToThePreviousBatch()
    {
        var output = Expand(AlgorithmId.Swing, new MetricPoint(100, 1), new MetricPoint(103, 4), new MetricPoint(103, 4), new MetricPoint(105, 6));

        Assert.Equal([Knot(103, 4), Between(104, 5), Knot(105, 6)], output);
    }

    [Fact]
    public void KnotsExactlyTMaxApart_AreJoined()
    {
        var output = Expand(AlgorithmId.Deadband, null, new MetricPoint(0, 7), new MetricPoint(60, 7));

        Assert.Equal(61, output.Count);
        Assert.All(output, sample => Assert.Equal(7, sample.Value));
        Assert.Equal(2, output.Count(sample => sample.IsKnot));
    }

    [Theory]
    [InlineData(61)]
    [InlineData(1_000_000_000)]
    public void KnotsMoreThanTMaxApart_AreNotJoined(long distance)
    {
        var output = Expand(AlgorithmId.Swing, null, new MetricPoint(0, 1), new MetricPoint(distance, 2));

        Assert.Equal([Knot(0, 1), Knot(distance, 2)], output);
    }

    [Fact]
    public void ExtremeTimestamps_DoNotOverflow()
    {
        var output = Expand(AlgorithmId.Swing, new MetricPoint(long.MinValue, 1), new MetricPoint(-5, 2), new MetricPoint(long.MaxValue, 3));

        Assert.Equal([Knot(-5, 2), Knot(long.MaxValue, 3)], output);
    }

    [Fact]
    public void NoKnots_AddsNothing()
    {
        Assert.Empty(Expand(AlgorithmId.Swing, new MetricPoint(1, 1)));
    }

    public static TheoryData<string, ReconstructionError> MalformedSequences => new()
    {
        { "decreasing", ReconstructionError.NonMonotonicTimestamps },
        { "three equal timestamps", ReconstructionError.NonMonotonicTimestamps },
        { "at the previous knot", ReconstructionError.NonMonotonicTimestamps },
        { "before the previous knot", ReconstructionError.NonMonotonicTimestamps },
        { "marker with another value", ReconstructionError.InvalidRunMarker },
        { "marker with another zero sign", ReconstructionError.InvalidRunMarker },
    };

    [Theory]
    [MemberData(nameof(MalformedSequences))]
    public void MalformedSequence_IsRejected(string scenario, ReconstructionError expected)
    {
        MetricPoint? previous = null;
        MetricPoint[] knots = scenario switch
        {
            "decreasing" => [new(10, 1), new(12, 2), new(11, 3)],
            "three equal timestamps" => [new(10, 1), new(10, 1), new(10, 1)],
            "marker with another value" => [new(10, 1), new(10, 2)],
            "marker with another zero sign" => [new(10, 0.0), new(10, -0.0)],
            _ => [new(scenario == "at the previous knot" ? 50 : 49, 1)],
        };
        if (scenario.EndsWith("previous knot", StringComparison.Ordinal))
        {
            previous = new MetricPoint(50, 1);
        }

        var error = SignalReconstructor.TryExpand(AlgorithmId.Swing, previous, knots, []);

        Assert.Equal(expected, error);
    }

    [Fact]
    public void RawAlgorithm_HasNoReconstruction()
    {
        var output = new List<ReconstructedSample>();

        var error = SignalReconstructor.TryExpand(AlgorithmId.Raw, null, [new MetricPoint(0, 1)], output);

        Assert.Equal(ReconstructionError.UnsupportedAlgorithm, error);
        Assert.Empty(output);
    }
}

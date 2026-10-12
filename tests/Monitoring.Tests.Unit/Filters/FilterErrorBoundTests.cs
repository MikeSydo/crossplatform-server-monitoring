using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;
using static Monitoring.Tests.Unit.Filters.FilterTestSupport;

namespace Monitoring.Tests.Unit.Filters;

/// <summary>Y_max &lt;= epsilon for every filter configuration, with the filter's own reconstruction method.</summary>
public class FilterErrorBoundTests
{
    private static readonly float[] Epsilons = [0f, 0.01f, 0.1f, 0.5f, 1f, 5f, 1000f];

    public static TheoryData<AlgorithmId, float, string> Configurations()
    {
        var data = new TheoryData<AlgorithmId, float, string>();
        foreach (var algorithm in new[] { AlgorithmId.Swing, AlgorithmId.Deadband })
        {
            foreach (var epsilon in Epsilons)
            {
                foreach (var trace in TraceNames)
                {
                    data.Add(algorithm, epsilon, trace);
                }
            }
        }

        foreach (var trace in TraceNames)
        {
            data.Add(AlgorithmId.Gorilla, 0f, trace);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Configurations))]
    public void MaximumAbsoluteError_NeverExceedsEpsilon(AlgorithmId algorithm, float epsilon, string traceName)
    {
        var trace = Trace(traceName);
        var filter = Create(algorithm, epsilon);

        var knots = Run(filter, trace);
        var error = MaxError(algorithm, trace, knots);

        Assert.Equal(algorithm, filter.Algorithm);
        Assert.Equal(epsilon, filter.Epsilon);
        Assert.True(
            error <= epsilon + Tolerance(algorithm, trace),
            $"Y_max {error:R} exceeds epsilon {epsilon:R} for {algorithm} on the {traceName} trace.");
    }

    [Theory]
    [MemberData(nameof(Configurations))]
    public void Knots_AreStrictlyOrderedAndNoMoreThanTheSamples(AlgorithmId algorithm, float epsilon, string traceName)
    {
        var trace = Trace(traceName);

        var knots = Run(Create(algorithm, epsilon), trace);

        Assert.InRange(knots.Count, 1, trace.Length + 1);
        Assert.Equal(trace[0], knots[0]);
        Assert.Equal(trace[^1].Timestamp, knots[^1].Timestamp);
        for (var i = 1; i < knots.Count; i++)
        {
            Assert.True(knots[i].Timestamp > knots[i - 1].Timestamp);
            Assert.True(double.IsFinite(knots[i].Value));
        }
    }

    [Theory]
    [InlineData(AlgorithmId.Swing)]
    [InlineData(AlgorithmId.Deadband)]
    [InlineData(AlgorithmId.Gorilla)]
    public void IdenticalInput_GivesIdenticalKnots(AlgorithmId algorithm)
    {
        var trace = Trace("noise");

        var first = Run(Create(algorithm, 0.5f), trace);
        var second = Run(Create(algorithm, 0.5f), trace);

        Assert.Equal(first, second);
    }

    [Theory]
    [InlineData(AlgorithmId.Swing)]
    [InlineData(AlgorithmId.Deadband)]
    public void LargerEpsilon_OnSmoothTraces_DoesNotNeedMoreKnots(AlgorithmId algorithm)
    {
        var trace = Trace("random walk");

        var tight = Run(Create(algorithm, 0.1f), trace).Count;
        var loose = Run(Create(algorithm, 5f), trace).Count;

        Assert.True(loose < tight, $"Expected fewer knots at the larger epsilon, got {loose} and {tight}.");
        Assert.True(tight < trace.Length);
    }

    [Fact]
    public void PassThrough_KeepsEverySampleExactly()
    {
        var trace = Trace("large noisy");

        var knots = Run(Create(AlgorithmId.Gorilla, 0f), trace);

        Assert.Equal(trace, knots.ToArray());
        Assert.Equal(0.0, MaxError(AlgorithmId.Gorilla, trace, knots));
    }

    [Fact]
    public void FlushInTheMiddle_KeepsTheBound()
    {
        // An anchor is a flush: closing segments early at arbitrary samples must never cost accuracy.
        foreach (var algorithm in new[] { AlgorithmId.Swing, AlgorithmId.Deadband })
        {
            var trace = Trace("random walk");
            var filter = Create(algorithm, 0.5f);
            var knots = new List<MetricPoint>();
            for (var i = 0; i < trace.Length; i++)
            {
                if (filter.TryAdd(trace[i], out var knot))
                {
                    knots.Add(knot);
                }

                if (i % 7 == 6 && filter.TryFlush(out var flushed))
                {
                    knots.Add(flushed);
                    Assert.Equal(trace[i].Timestamp, flushed.Timestamp);
                }
            }

            if (filter.TryFlush(out var last))
            {
                knots.Add(last);
            }

            var error = MaxError(algorithm, trace, knots);
            Assert.True(error <= 0.5 + Tolerance(algorithm, trace), $"Y_max {error:R} for {algorithm}.");
        }
    }
}

using Monitoring.Shared.Filters;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;
using static Monitoring.Tests.Unit.Filters.FilterTestSupport;

namespace Monitoring.Tests.Unit.Filters;

public class AnchorPolicyTests
{
    [Fact]
    public void Constants_MatchTheDocumentedPipeline()
    {
        Assert.Equal(60, AnchorPolicy.TMaxSeconds);
        Assert.Equal(2, AnchorPolicy.MaxSampleGapSeconds);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(59, false)]
    [InlineData(60, true)]
    [InlineData(61, true)]
    public void Anchor_IsDueWhenNoKnotWasEmittedForTMax(int elapsed, bool expected)
    {
        Assert.Equal(expected, AnchorPolicy.IsDue(Start, Start + elapsed));
    }

    [Theory]
    [InlineData(60, false)]
    [InlineData(61, true)]
    public void Anchor_IsOverdueOnlyPastTMax(int elapsed, bool expected)
    {
        Assert.Equal(expected, AnchorPolicy.IsOverdue(Start, Start + elapsed));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(3600, true)]
    public void Gap_IsMoreThanTwoSeconds(int elapsed, bool expected)
    {
        Assert.Equal(expected, AnchorPolicy.IsGap(Start, Start + elapsed));
    }

    [Fact]
    public void PassThroughFilter_EmitsEverySampleAndHasNothingToFlush()
    {
        var filter = new PassThroughFilter();
        var sample = new MetricPoint(Start, 3.25);

        Assert.True(filter.TryAdd(sample, out var knot));
        Assert.Equal(sample, knot);
        Assert.False(filter.TryFlush(out _));
        Assert.Equal(AlgorithmId.Gorilla, filter.Algorithm);
        Assert.Equal(0f, filter.Epsilon);

        filter.Reset();
        Assert.True(filter.TryAdd(sample, out _));
    }
}

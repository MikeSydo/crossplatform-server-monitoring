using Monitoring.Agent.Mock;
using Monitoring.Shared.Metrics;

namespace Monitoring.Tests.Unit.Agent;

public class MockTraceGeneratorTests
{
    private const long Start = 1_760_000_000;
    private const int Duration = 7200;

    public static TheoryData<MetricKind> AllKinds => new(MockTraceGenerator.Kinds);

    [Theory]
    [MemberData(nameof(AllKinds))]
    public void SameSeed_GivesIdenticalTrace(MetricKind kind)
    {
        var first = new MockTraceGenerator(42).Generate(kind, Start, Duration);
        var second = new MockTraceGenerator(42).Generate(kind, Start, Duration);

        Assert.Equal(first, second);
    }

    [Theory]
    [MemberData(nameof(AllKinds))]
    public void DifferentSeed_GivesDifferentTrace(MetricKind kind)
    {
        var first = new MockTraceGenerator(42).Generate(kind, Start, Duration);
        var second = new MockTraceGenerator(43).Generate(kind, Start, Duration);

        Assert.NotEqual(first, second);
    }

    [Theory]
    [MemberData(nameof(AllKinds))]
    public void Timestamps_IncreaseAndStayInsideTheRequestedWindow(MetricKind kind)
    {
        var points = new MockTraceGenerator(42).Generate(kind, Start, Duration);

        Assert.NotEmpty(points);
        Assert.All(points, p => Assert.InRange(p.Timestamp, Start, Start + Duration - 1));
        for (var i = 1; i < points.Length; i++)
        {
            Assert.True(points[i].Timestamp > points[i - 1].Timestamp);
        }
    }

    [Theory]
    [MemberData(nameof(AllKinds))]
    public void Values_AreFiniteAndInRange(MetricKind kind)
    {
        var points = new MockTraceGenerator(42).Generate(kind, Start, Duration);
        var isPercent = kind is MetricKind.CpuUsage or MetricKind.MemUsed or MetricKind.DiskUsed;

        Assert.All(points, p =>
        {
            Assert.True(double.IsFinite(p.Value));
            Assert.True(p.Value >= 0);
            if (isPercent)
            {
                Assert.True(p.Value <= 100);
            }
        });
    }

    [Theory]
    [MemberData(nameof(AllKinds))]
    public void LongTrace_ContainsGapsLongerThanTwoSeconds(MetricKind kind)
    {
        var points = new MockTraceGenerator(42).Generate(kind, Start, 6 * Duration);

        var gaps = 0;
        for (var i = 1; i < points.Length; i++)
        {
            if (points[i].Timestamp - points[i - 1].Timestamp > 2)
            {
                gaps++;
            }
        }

        Assert.True(gaps > 0, $"Expected a gap in the {kind} trace.");
    }

    [Fact]
    public void NetworkTrace_HasExactZeroPlateausAndBursts()
    {
        var points = new MockTraceGenerator(42).Generate(MetricKind.NetRx, Start, Duration);

        Assert.Contains(points, p => p.Value == 0);
        Assert.Contains(points, p => p.Value > 100_000);
    }
}

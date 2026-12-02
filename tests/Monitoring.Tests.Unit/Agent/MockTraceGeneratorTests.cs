using System.Globalization;
using System.Security.Cryptography;
using System.Text;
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

    public static TheoryData<MockProfile, MetricKind> ProfilesAndKinds()
    {
        var cases = new TheoryData<MockProfile, MetricKind>();
        foreach (var profile in new[] { MockProfile.Idle, MockProfile.Load })
        {
            foreach (var kind in MockTraceGenerator.Kinds)
            {
                cases.Add(profile, kind);
            }
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(ProfilesAndKinds))]
    public void Profiles_AreDeterministic_IncreasingAndInRange(MockProfile profile, MetricKind kind)
    {
        var first = new MockTraceGenerator(42, profile).Generate(kind, Start, Duration);
        var second = new MockTraceGenerator(42, profile).Generate(kind, Start, Duration);
        var isPercent = kind is MetricKind.CpuUsage or MetricKind.MemUsed or MetricKind.DiskUsed;

        Assert.Equal(first, second);
        Assert.NotEqual(first, new MockTraceGenerator(42, MockProfile.Mixed).Generate(kind, Start, Duration));
        Assert.All(first, p => Assert.True(double.IsFinite(p.Value) && p.Value >= 0 && (!isPercent || p.Value <= 100)));
        for (var i = 1; i < first.Length; i++)
        {
            Assert.True(first[i].Timestamp > first[i - 1].Timestamp);
        }
    }

    [Fact]
    public void LoadProfile_IsBusierThanIdle()
    {
        double Mean(MockProfile profile, MetricKind kind) =>
            new MockTraceGenerator(42, profile).Generate(kind, Start, 6 * Duration).Average(p => p.Value);

        Assert.True(Mean(MockProfile.Idle, MetricKind.CpuUsage) < 10);
        Assert.True(Mean(MockProfile.Load, MetricKind.CpuUsage) > 40);
        Assert.True(Mean(MockProfile.Idle, MetricKind.NetRx) < 5_000);
        Assert.True(Mean(MockProfile.Load, MetricKind.NetRx) > 1_000_000);
    }

    [Theory]
    [InlineData("mixed", MockProfile.Mixed)]
    [InlineData("IDLE", MockProfile.Idle)]
    [InlineData("load", MockProfile.Load)]
    public void ProfileNames_Parse(string name, MockProfile expected)
    {
        Assert.True(MockTraceGenerator.TryParseProfile(name, out var profile));
        Assert.Equal(expected, profile);
        Assert.False(MockTraceGenerator.TryParseProfile("busy", out _));
    }

    [Fact]
    public void TraceFileName_KeepsTheOriginalNameForTheMixedProfile()
    {
        Assert.Equal("mock-seed42-start1760000000-3600s.csv", MockFeedCommand.TraceFileName(MockProfile.Mixed, 42, Start, 3600));
        Assert.Equal("mock-idle-seed42-start1760000000-86400s.csv", MockFeedCommand.TraceFileName(MockProfile.Idle, 42, Start, 86400));
    }

    // Earlier results must stay reproducible: the mixed seed 42 hour hashes like the CSV mock-feed exported before the load profiles existed.
    [Fact]
    public void MixedProfile_IsUnchanged()
    {
        var generator = new MockTraceGenerator(42);
        var csv = new StringBuilder("metric,timestamp,value\n");
        foreach (var kind in MockTraceGenerator.Kinds)
        {
            foreach (var point in generator.Generate(kind, Start, 3600))
            {
                csv.Append(CultureInfo.InvariantCulture, $"{(byte)kind},{point.Timestamp},{point.Value:R}").Append('\n');
            }
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(csv.ToString())));
        Assert.Equal("cd9e558c2c9a2db002dbc3838fd0685fc7bbb75cd21471f7af02149d2ac4540e", hash);
    }
}

using System.IO.Compression;
using System.Net;
using Monitoring.Agent.Mock;
using Monitoring.Agent.Transport;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Tests.Unit.Agent;

/// <summary>Offline replay (decision A39): the same bytes as mock-feed and the error bound for every configuration.</summary>
public class TraceReplayTests
{
    private const long Start = 1_760_000_000;
    private const int Duration = 7200;

    private sealed class AcceptingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted));
    }

    private static (MetricKind Kind, MetricPoint[] Points)[] Trace(MockProfile profile, int seed = 42, int duration = Duration)
    {
        var generator = new MockTraceGenerator(seed, profile);
        return MockTraceGenerator.Kinds.Select(kind => (kind, generator.Generate(kind, Start, duration))).ToArray();
    }

    private static BatchSender Sender() => new(new HttpClient(new AcceptingHandler()) { BaseAddress = new Uri("http://backend.test") }, "token");

    public static TheoryData<MockProfile, AlgorithmId, int> FeedCases()
    {
        var cases = new TheoryData<MockProfile, AlgorithmId, int>();
        foreach (var profile in Enum.GetValues<MockProfile>())
        {
            foreach (var algorithm in new[] { AlgorithmId.Swing, AlgorithmId.Deadband, AlgorithmId.Gorilla })
            {
                cases.Add(profile, algorithm, 30);
            }

            cases.Add(profile, AlgorithmId.Swing, 10);
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(FeedCases))]
    public async Task Replay_CountsTheSameBodyBytesAsMockFeed(MockProfile profile, AlgorithmId algorithm, int flush)
    {
        var traces = Trace(profile);
        var epsilons = ReplayCommand.EpsilonsFor(1, traces);

        var fed = await MockFeedCommand.FeedOptimizedAsync(Sender(), Guid.NewGuid(), algorithm, epsilons, Start, Duration, flush, traces, default);
        var replayed = TraceReplay.Run(new ReplayConfig(algorithm, flush, 1, epsilons), traces, Start);

        Assert.Null(fed.Failure);
        Assert.Equal(fed.BodyBytes, replayed.BodyBytes);
        Assert.Equal(fed.Batches, replayed.Batches);
        Assert.Equal(fed.Points, replayed.Series.Sum(s => s.RawPoints));
    }

    [Theory]
    [InlineData(MockProfile.Mixed)]
    [InlineData(MockProfile.Idle)]
    [InlineData(MockProfile.Load)]
    public async Task RawReplay_CountsTheSameBodyBytesAsTheRawFeed(MockProfile profile)
    {
        var traces = Trace(profile);

        var fed = await MockFeedCommand.FeedAsync(Sender(), Guid.NewGuid(), Start, Duration, 30, traces, default);
        var replayed = TraceReplay.Run(new ReplayConfig(AlgorithmId.Raw, 30, null, new MockEpsilons(0, 0, 0, 0)), traces, Start);

        Assert.Null(fed.Failure);
        Assert.Equal(fed.BodyBytes, replayed.BodyBytes);
        Assert.Equal(fed.Batches, replayed.Batches);
        Assert.All(replayed.Series, s => Assert.Equal(s.RawPoints * ProtocolConstants.RawPointSize, s.StreamBytes));
    }

    public static TheoryData<MockProfile, double> BoundCases()
    {
        var cases = new TheoryData<MockProfile, double>();
        foreach (var profile in Enum.GetValues<MockProfile>())
        {
            foreach (var percent in new[] { 0.1, 1, 5 })
            {
                cases.Add(profile, percent);
            }
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(BoundCases))]
    public void EveryConfiguration_StaysWithinEpsilon_AtExactlyTheTraceTimestamps(MockProfile profile, double percent)
    {
        var traces = Trace(profile, seed: 7, duration: 3 * 3600);
        var configs = ReplayCommand.Configurations(
            [AlgorithmId.Raw, AlgorithmId.Gorilla, AlgorithmId.Swing, AlgorithmId.Deadband], [10, 30], [percent], null, traces);

        foreach (var config in configs)
        {
            var result = TraceReplay.Run(config, traces);
            foreach (var series in result.Series)
            {
                var points = traces.Single(t => t.Kind == series.Kind).Points.Length;
                Assert.Equal(points, series.Compared);
                Assert.Equal(0, series.Missing);
                Assert.Equal(0, series.Extra);
                Assert.Equal(points, series.RawPoints);
                Assert.True(series.ErrorMax <= series.Epsilon, $"{config} {series.Kind}: {series.ErrorMax} > {series.Epsilon}");
                if (config.Algorithm is AlgorithmId.Raw or AlgorithmId.Gorilla)
                {
                    Assert.Equal(0, series.ErrorMax);
                }
            }
        }
    }

    // Real agents miss a tick now and then (two samples 2 s apart). That is not a gap, so the backend
    // reconstructs the missing second; the replay counts it as filled, never as an extra point.
    [Theory]
    [InlineData(AlgorithmId.Swing)]
    [InlineData(AlgorithmId.Deadband)]
    [InlineData(AlgorithmId.Gorilla)]
    public void MissedTick_IsFilledByTheReconstruction_NotCountedAsExtra(AlgorithmId algorithm)
    {
        var full = Trace(MockProfile.Load, seed: 3, duration: 3600);
        var missed = new HashSet<long> { Start + 500, Start + 1234, Start + 2900 };
        var traces = full
            .Select(t => (t.Kind, t.Points.Where(p => !missed.Contains(p.Timestamp)).ToArray()))
            .ToArray();
        var epsilons = algorithm == AlgorithmId.Gorilla ? new MockEpsilons(0, 0, 0, 0) : ReplayCommand.EpsilonsFor(1, traces);

        var result = TraceReplay.Run(new ReplayConfig(algorithm, 30, 1, epsilons), traces, Start);

        Assert.All(result.Series, series =>
        {
            var points = traces.Single(t => t.Kind == series.Kind).Item2;
            var filledSeconds = missed.Count(t => points.Any(p => p.Timestamp == t - 1) && points.Any(p => p.Timestamp == t + 1));
            Assert.Equal(points.Length, series.Compared);
            Assert.Equal(0, series.Missing);
            Assert.Equal(0, series.Extra);
            Assert.Equal(filledSeconds, series.Filled);
            Assert.True(series.ErrorMax <= series.Epsilon);
        });
    }

    [Fact]
    public void EpsilonPercent_IsAShareOfTheRange_RoundedToFloat32_WithTheSmallerNetworkRange()
    {
        MetricPoint[] Line(double low, double high) => [new(Start, low), new(Start + 1, high)];
        (MetricKind, MetricPoint[])[] traces =
        [
            (MetricKind.CpuUsage, Line(10, 60)),
            (MetricKind.MemUsed, Line(30, 31)),
            (MetricKind.DiskUsed, Line(50, 50)),
            (MetricKind.NetRx, Line(0, 1e6)),
            (MetricKind.NetTx, Line(0, 3e5)),
        ];

        var epsilons = ReplayCommand.EpsilonsFor(1, traces);

        Assert.Equal((float)(1.0 / 100 * 50), epsilons.Cpu);
        Assert.Equal((float)(1.0 / 100 * 1), epsilons.Mem);
        Assert.Equal(0f, epsilons.Disk);
        Assert.Equal(3000f, epsilons.Net);
    }

    [Fact]
    public void JsonBytes_MatchTheLevelOneFormat()
    {
        MetricPoint[] points = [new(1760000000, 45.2), new(1760000001, 7)];

        // [{"t":1760000000,"v":45.2},{"t":1760000001,"v":7}]
        Assert.Equal("[{\"t\":1760000000,\"v\":45.2},{\"t\":1760000001,\"v\":7}]".Length, ReplayCommand.JsonBytes(points));
    }

    [Fact]
    public void TraceReader_ReadsInterleavedAndCompressedTraces()
    {
        var csv = "metric,timestamp,value\n1,10,1.5\n2,10,40\n1,11,2.5\n2,11,41\n1,12,NaN\n";
        var plain = TraceReader.Read(new StringReader(csv));

        var path = Path.Combine(Path.GetTempPath(), $"trace-{Guid.NewGuid():N}.csv.gz");
        try
        {
            using (var file = File.Create(path))
            using (var gzip = new GZipStream(file, CompressionLevel.Fastest))
            using (var writer = new StreamWriter(gzip))
            {
                writer.Write(csv);
            }

            var compressed = TraceReader.Read(path);

            Assert.Equal(2, plain.Length);
            Assert.Equal([new MetricPoint(10, 1.5), new MetricPoint(11, 2.5)], plain[0].Points);
            Assert.Equal(MetricKind.MemUsed, plain[1].Kind);
            Assert.Equal(plain[0].Points, compressed[0].Points);
            Assert.Equal(plain[1].Points, compressed[1].Points);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TraceReader_RejectsAFileWithoutTheHeader() =>
        Assert.Throws<InvalidDataException>(() => TraceReader.Read(new StringReader("1,10,1.5\n")));
}

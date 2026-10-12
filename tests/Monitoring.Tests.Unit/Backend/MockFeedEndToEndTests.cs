using System.Globalization;
using Monitoring.Agent.Mock;
using Monitoring.Agent.Transport;
using Monitoring.Shared.Contracts;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;
using Monitoring.Tests.Unit.Filters;

namespace Monitoring.Tests.Unit.Backend;

[Collection(BackendCollection.Name)]
public class MockFeedEndToEndTests(BackendFixture backend)
{
    private const long Start = 1_760_000_000;
    private const int Duration = 600;
    private const int Flush = 30;

    [Fact]
    public async Task DevHosts_AreSeededInDevelopment()
    {
        Assert.Equal(2, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM app.host WHERE id = ANY(@ids) AND status = 'Active'",
            ("ids", new[] { DevHosts.Raw, DevHosts.Optimized })));
    }

    [Fact]
    public async Task FedTrace_IsStoredPointForPoint_WithCountersThatMatchTheWire()
    {
        var generator = new MockTraceGenerator(42);
        var traces = MockTraceGenerator.Kinds
            .Select(kind => (Kind: kind, Points: generator.Generate(kind, Start, Duration)))
            .ToArray();

        var result = await MockFeedCommand.FeedAsync(
            new BatchSender(backend.Client), DevHosts.Raw, Start, Duration, Flush, traces, CancellationToken.None);

        Assert.Null(result.Failure);
        var totalPoints = traces.Sum(t => t.Points.Length);
        Assert.Equal(totalPoints, result.Points);

        var host = ("h", (object)DevHosts.Raw);
        Assert.Equal(result.Batches, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM telemetry.ingest_batch WHERE host_id = @h", host));
        Assert.Equal(result.BodyBytes, await backend.ScalarAsync<long>(
            "SELECT sum(payload_bytes) FROM telemetry.ingest_batch WHERE host_id = @h", host));
        Assert.Equal(totalPoints, await backend.ScalarAsync<long>(
            "SELECT sum(b.raw_point_count) FROM telemetry.batch_series b JOIN telemetry.metric_series m ON m.id = b.series_id WHERE m.host_id = @h",
            host));
        Assert.Equal(totalPoints, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM telemetry.metric_sample s JOIN telemetry.metric_series m ON m.id = s.series_id WHERE m.host_id = @h",
            host));

        foreach (var (kind, points) in traces)
        {
            await AssertSeriesStoredExactlyAsync(kind, points);
        }
    }

    private async Task AssertSeriesStoredExactlyAsync(MetricKind kind, MetricPoint[] expected)
    {
        await using var command = backend.DataSource.CreateCommand(
            """
            SELECT extract(epoch FROM s.ts)::bigint, s.value
            FROM telemetry.metric_sample s JOIN telemetry.metric_series m ON m.id = s.series_id
            WHERE m.host_id = @h AND m.metric_kind_id = @k ORDER BY s.ts
            """);
        command.Parameters.AddWithValue("h", DevHosts.Raw);
        command.Parameters.AddWithValue("k", (short)kind);
        await using var reader = await command.ExecuteReaderAsync();

        foreach (var point in expected)
        {
            Assert.True(await reader.ReadAsync(), $"Missing stored point for {kind} at {point.Timestamp}.");
            Assert.Equal(point.Timestamp, reader.GetInt64(0));
            Assert.Equal(point.Value, reader.GetDouble(1));
        }

        Assert.False(await reader.ReadAsync(), $"Unexpected extra stored points for {kind}.");
    }

    /// <summary>
    /// The same trace through both endpoints: the optimized host must hold a point at exactly the
    /// timestamps of the raw host, each within epsilon of the raw value.
    /// </summary>
    [Theory]
    [InlineData(AlgorithmId.Swing)]
    [InlineData(AlgorithmId.Deadband)]
    [InlineData(AlgorithmId.Gorilla)]
    public async Task OptimizedFeed_StoresTheRawSignalWithinEpsilon_AtTheSameTimestamps(AlgorithmId algorithm)
    {
        const int duration = 3600;
        var rawHost = await backend.CreateHostAsync();
        var optimizedHost = await backend.CreateHostAsync();
        var generator = new MockTraceGenerator(42);
        var traces = MockTraceGenerator.Kinds
            .Select(kind => (Kind: kind, Points: generator.Generate(kind, Start, duration)))
            .ToArray();
        var sender = new BatchSender(backend.Client);
        var epsilons = MockEpsilons.Default;

        var raw = await MockFeedCommand.FeedAsync(sender, rawHost, Start, duration, Flush, traces, CancellationToken.None);
        var optimized = await MockFeedCommand.FeedOptimizedAsync(
            sender, optimizedHost, algorithm, epsilons, Start, duration, Flush, traces, CancellationToken.None);

        Assert.Null(raw.Failure);
        Assert.Null(optimized.Failure);
        Assert.Equal(raw.Points, optimized.Points);

        var host = ("h", (object)optimizedHost);
        Assert.Equal(optimized.Batches, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM telemetry.ingest_batch WHERE host_id = @h AND algorithm_id = @a", host, ("a", (short)algorithm)));
        Assert.Equal(optimized.BodyBytes, await backend.ScalarAsync<long>(
            "SELECT sum(payload_bytes) FROM telemetry.ingest_batch WHERE host_id = @h", host));
        Assert.Equal(optimized.Points, await backend.ScalarAsync<long>(
            "SELECT sum(b.raw_point_count) FROM telemetry.batch_series b JOIN telemetry.metric_series m ON m.id = b.series_id WHERE m.host_id = @h",
            host));

        foreach (var (kind, points) in traces)
        {
            var baseline = await LoadSeriesAsync(rawHost, kind);
            var stored = await LoadSeriesAsync(optimizedHost, kind);
            var epsilon = algorithm == AlgorithmId.Gorilla ? 0f : epsilons.For(kind);

            Assert.Equal(points, baseline);
            Assert.Equal(baseline.Select(p => p.Timestamp), stored.Select(p => p.Timestamp));
            var error = baseline.Zip(stored).Max(pair => Math.Abs(pair.First.Value - pair.Second.Value));
            Assert.True(
                error <= epsilon + FilterTestSupport.Tolerance(algorithm, points),
                $"Y_max {error:R} exceeds epsilon {epsilon:R} for {algorithm} on {kind}.");

            // Every section of the series carries the epsilon the filter worked with.
            Assert.Equal(0, await backend.ScalarAsync<long>(
                """
                SELECT count(*) FROM telemetry.batch_series b JOIN telemetry.metric_series m ON m.id = b.series_id
                WHERE m.host_id = @h AND m.metric_kind_id = @k AND b.epsilon <> @e
                """,
                host,
                ("k", (short)kind),
                ("e", (double)epsilon)));
        }
    }

    private async Task<MetricPoint[]> LoadSeriesAsync(Guid hostId, MetricKind kind)
    {
        await using var command = backend.DataSource.CreateCommand(
            """
            SELECT extract(epoch FROM s.ts)::bigint, s.value
            FROM telemetry.metric_sample s JOIN telemetry.metric_series m ON m.id = s.series_id
            WHERE m.host_id = @h AND m.metric_kind_id = @k ORDER BY s.ts
            """);
        command.Parameters.AddWithValue("h", hostId);
        command.Parameters.AddWithValue("k", (short)kind);
        await using var reader = await command.ExecuteReaderAsync();
        var points = new List<MetricPoint>();
        while (await reader.ReadAsync())
        {
            points.Add(new MetricPoint(reader.GetInt64(0), reader.GetDouble(1)));
        }

        return [.. points];
    }

    [Fact]
    public async Task ExportedCsv_RoundTripsTheOriginalTrace()
    {
        var generator = new MockTraceGenerator(7);
        var traces = MockTraceGenerator.Kinds
            .Select(kind => (Kind: kind, Points: generator.Generate(kind, Start, Duration)))
            .ToArray();
        var directory = Path.Combine(Path.GetTempPath(), $"mock-export-{Guid.NewGuid():N}");
        var file = Path.Combine(directory, "trace.csv");

        try
        {
            await TraceExporter.ExportAsync(file, traces, CancellationToken.None);

            var lines = await File.ReadAllLinesAsync(file);
            Assert.Equal("metric,timestamp,value", lines[0]);
            var parsed = lines.Skip(1)
                .Select(line => line.Split(','))
                .Select(f => (
                    Kind: (MetricKind)byte.Parse(f[0], CultureInfo.InvariantCulture),
                    Point: new MetricPoint(long.Parse(f[1], CultureInfo.InvariantCulture), double.Parse(f[2], CultureInfo.InvariantCulture))))
                .ToArray();

            foreach (var (kind, points) in traces)
            {
                Assert.Equal(points, parsed.Where(p => p.Kind == kind).Select(p => p.Point).ToArray());
            }
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}

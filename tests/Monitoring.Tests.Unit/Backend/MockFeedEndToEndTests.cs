using System.Globalization;
using Monitoring.Agent.Mock;
using Monitoring.Agent.Transport;
using Monitoring.Shared.Contracts;
using Monitoring.Shared.Metrics;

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

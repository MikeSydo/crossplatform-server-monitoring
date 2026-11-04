using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Tests.Unit.Backend;

[Collection(BackendCollection.Name)]
public class OptimizedIngestEndpointTests(BackendFixture backend)
{
    private const string Path = "/api/agent/batches";
    private const long S = TestBatches.Start;

    // A run start, a rise over four seconds, and a flat end.
    private static readonly MetricPoint[] Knots = [new(S, 10), new(S, 10), new(S + 4, 20), new(S + 6, 20)];

    // Authenticates as the host named in the envelope, or as asHost for bodies too broken to name one.
    private Task<HttpResponseMessage> PostAsync(byte[] body, string? contentType = "application/octet-stream", Guid? asHost = null) =>
        backend.PostBatchAsync(Path, body, contentType, asHost);

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("code").GetString();
    }

    private Task<long> CountAsync(string table, Guid hostId) => backend.ScalarAsync<long>(
        table switch
        {
            "ingest_batch" => "SELECT count(*) FROM telemetry.ingest_batch WHERE host_id = @h",
            "metric_series" => "SELECT count(*) FROM telemetry.metric_series WHERE host_id = @h",
            "metric_sample" => "SELECT count(*) FROM telemetry.metric_sample s JOIN telemetry.metric_series m ON m.id = s.series_id WHERE m.host_id = @h",
            "batch_series" => "SELECT count(*) FROM telemetry.batch_series b JOIN telemetry.metric_series m ON m.id = b.series_id WHERE m.host_id = @h",
            _ => throw new ArgumentOutOfRangeException(nameof(table)),
        },
        ("h", hostId));

    private async Task<(long Offset, double Value, short Kind)[]> SamplesAsync(Guid host, MetricKind kind = MetricKind.CpuUsage)
    {
        await using var command = backend.DataSource.CreateCommand(
            """
            SELECT extract(epoch FROM s.ts)::bigint, s.value, s.kind
            FROM telemetry.metric_sample s JOIN telemetry.metric_series m ON m.id = s.series_id
            WHERE m.host_id = @h AND m.metric_kind_id = @k ORDER BY s.ts
            """);
        command.Parameters.AddWithValue("h", host);
        command.Parameters.AddWithValue("k", (short)kind);
        await using var reader = await command.ExecuteReaderAsync();
        var samples = new List<(long, double, short)>();
        while (await reader.ReadAsync())
        {
            samples.Add((reader.GetInt64(0) - S, reader.GetDouble(1), reader.GetInt16(2)));
        }

        return [.. samples];
    }

    [Fact]
    public async Task SwingBatch_Returns202_AndStoresTheLinearReconstructionWithCounters()
    {
        var host = await backend.CreateHostAsync();
        var body = TestBatches.Optimized(
            host, AlgorithmId.Swing, new OptimizedSeries(MetricKind.CpuUsage, Knots, Epsilon: 0.5f, RawCount: 7, AnchorCount: 1));

        var response = await PostAsync(body);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        // Knots are kind 1, the seconds between them kind 0. The repeated run-start knot is stored once.
        (long, double, short)[] expected =
        [
            (0, 10, 1), (1, 12.5, 0), (2, 15, 0), (3, 17.5, 0), (4, 20, 1), (5, 20, 0), (6, 20, 1),
        ];
        Assert.Equal(expected, await SamplesAsync(host));

        Assert.Equal(body.Length, await backend.ScalarAsync<int>(
            "SELECT payload_bytes FROM telemetry.ingest_batch WHERE host_id = @h", ("h", host)));
        Assert.Equal((short)AlgorithmId.Swing, await backend.ScalarAsync<short>(
            "SELECT algorithm_id FROM telemetry.ingest_batch WHERE host_id = @h", ("h", host)));
        Assert.Equal(S, await backend.ScalarAsync<long>(
            "SELECT extract(epoch FROM first_ts)::bigint FROM telemetry.ingest_batch WHERE host_id = @h", ("h", host)));
        Assert.Equal(S + 6, await backend.ScalarAsync<long>(
            "SELECT extract(epoch FROM last_ts)::bigint FROM telemetry.ingest_batch WHERE host_id = @h", ("h", host)));

        await using (var command = backend.DataSource.CreateCommand(
            """
            SELECT raw_point_count, knot_count, anchor_count, encoded_bytes, epsilon
            FROM telemetry.batch_series b JOIN telemetry.metric_series m ON m.id = b.series_id
            WHERE m.host_id = @h
            """))
        {
            command.Parameters.AddWithValue("h", host);
            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(7, reader.GetInt32(0));
            Assert.Equal(4, reader.GetInt32(1));
            Assert.Equal(1, reader.GetInt32(2));
            Assert.Equal(body.Length - TestBatches.StreamOffset, reader.GetInt32(3));
            Assert.Equal(0.5, reader.GetDouble(4));
            Assert.False(await reader.ReadAsync());
        }

        Assert.True(await backend.ScalarAsync<bool>(
            "SELECT last_seen_at IS NOT NULL FROM app.host WHERE id = @h", ("h", host)));
        Assert.Equal(S + 6, await backend.ScalarAsync<long>(
            "SELECT extract(epoch FROM last_knot_ts)::bigint FROM telemetry.metric_series WHERE host_id = @h", ("h", host)));
        Assert.Equal(20.0, await backend.ScalarAsync<double>(
            "SELECT last_knot_value FROM telemetry.metric_series WHERE host_id = @h", ("h", host)));
    }

    [Fact]
    public async Task DeadbandBatch_IsReconstructedWithStepHold()
    {
        var host = await backend.CreateHostAsync();

        var response = await PostAsync(TestBatches.Optimized(host, AlgorithmId.Deadband, new OptimizedSeries(MetricKind.CpuUsage, Knots)));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        (long, double, short)[] expected =
        [
            (0, 10, 1), (1, 10, 0), (2, 10, 0), (3, 10, 0), (4, 20, 1), (5, 20, 0), (6, 20, 1),
        ];
        Assert.Equal(expected, await SamplesAsync(host));
        Assert.Equal((short)AlgorithmId.Deadband, await backend.ScalarAsync<short>(
            "SELECT algorithm_id FROM telemetry.ingest_batch WHERE host_id = @h", ("h", host)));
    }

    [Fact]
    public async Task PassThroughBatch_IsStoredWithEpsilonZero_AndAMissedTickIsInterpolated()
    {
        var host = await backend.CreateHostAsync();
        MetricPoint[] knots = [new(S, 1), new(S, 1), new(S + 1, 2), new(S + 3, 4)];

        var response = await PostAsync(TestBatches.Optimized(
            host, AlgorithmId.Gorilla, new OptimizedSeries(MetricKind.MemUsed, knots, Epsilon: 0f)));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        (long, double, short)[] expected = [(0, 1, 1), (1, 2, 1), (2, 3, 0), (3, 4, 1)];
        Assert.Equal(expected, await SamplesAsync(host, MetricKind.MemUsed));
        Assert.Equal(0.0, await backend.ScalarAsync<double>(
            "SELECT epsilon FROM telemetry.batch_series b JOIN telemetry.metric_series m ON m.id = b.series_id WHERE m.host_id = @h",
            ("h", host)));
    }

    [Theory]
    [InlineData(AlgorithmId.Swing, 14.0, 16.0)]
    [InlineData(AlgorithmId.Deadband, 12.0, 12.0)]
    public async Task NextBatch_IsJoinedToTheStoredLastKnot(AlgorithmId algorithm, double third, double fourth)
    {
        var host = await backend.CreateHostAsync();
        MetricPoint[] first = [new(S, 10), new(S, 10), new(S + 2, 12)];
        MetricPoint[] second = [new(S + 5, 18)];

        Assert.Equal(HttpStatusCode.Accepted, (await PostAsync(
            TestBatches.Optimized(host, algorithm, new OptimizedSeries(MetricKind.CpuUsage, first)))).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await PostAsync(
            TestBatches.Optimized(host, algorithm, new OptimizedSeries(MetricKind.CpuUsage, second)))).StatusCode);

        // The segment that was open when the first batch was sealed is closed by the knot of the second batch.
        var samples = await SamplesAsync(host);
        Assert.Equal(new long[] { 0, 1, 2, 3, 4, 5 }, samples.Select(s => s.Offset));
        Assert.Equal((3L, third, (short)0), samples[3]);
        Assert.Equal((4L, fourth, (short)0), samples[4]);
        Assert.Equal((5L, 18.0, (short)1), samples[5]);
        Assert.Equal(1, await CountAsync("metric_series", host));
        Assert.Equal(2, await CountAsync("batch_series", host));
    }

    [Fact]
    public async Task RunStartMarker_KeepsTheBackendFromBridgingAGap()
    {
        var host = await backend.CreateHostAsync();
        MetricPoint[] first = [new(S, 10), new(S, 10), new(S + 2, 12)];
        MetricPoint[] second = [new(S + 5, 18), new(S + 5, 18), new(S + 7, 20), new(S + 20, 5), new(S + 20, 5)];

        await PostAsync(TestBatches.Optimized(host, AlgorithmId.Swing, new OptimizedSeries(MetricKind.CpuUsage, first)));
        var response = await PostAsync(TestBatches.Optimized(host, AlgorithmId.Swing, new OptimizedSeries(MetricKind.CpuUsage, second)));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var samples = await SamplesAsync(host);
        Assert.Equal(new long[] { 0, 1, 2, 5, 6, 7, 20 }, samples.Select(s => s.Offset));
    }

    [Fact]
    public async Task KnotsMoreThanTMaxApart_AreNotJoined()
    {
        var host = await backend.CreateHostAsync();
        MetricPoint[] first = [new(S, 1), new(S, 1), new(S + 61, 2)];
        MetricPoint[] second = [new(S + 5000, 3)];

        await PostAsync(TestBatches.Optimized(host, AlgorithmId.Deadband, new OptimizedSeries(MetricKind.CpuUsage, first)));
        var response = await PostAsync(TestBatches.Optimized(host, AlgorithmId.Deadband, new OptimizedSeries(MetricKind.CpuUsage, second)));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(new long[] { 0, 61, 5000 }, (await SamplesAsync(host)).Select(s => s.Offset));
    }

    [Fact]
    public async Task SeveralSeries_AreStoredIndependently()
    {
        var host = await backend.CreateHostAsync();
        MetricPoint[] net = [new(S, 1000), new(S, 1000), new(S + 2, 3000)];

        var response = await PostAsync(TestBatches.Optimized(
            host,
            AlgorithmId.Swing,
            new OptimizedSeries(MetricKind.CpuUsage, Knots),
            new OptimizedSeries(MetricKind.NetRx, net, Epsilon: 100f)));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(2, await CountAsync("metric_series", host));
        Assert.Equal(2, await CountAsync("batch_series", host));
        Assert.Equal(7, (await SamplesAsync(host)).Length);
        (long, double, short)[] expected = [(0, 1000, 1), (1, 2000, 0), (2, 3000, 1)];
        Assert.Equal(expected, await SamplesAsync(host, MetricKind.NetRx));
    }

    [Fact]
    public async Task DuplicateBatchId_Returns200_AndWritesNothingElse()
    {
        var host = await backend.CreateHostAsync();
        var body = TestBatches.Optimized(host, AlgorithmId.Swing, new OptimizedSeries(MetricKind.CpuUsage, Knots));

        var first = await PostAsync(body);
        var second = await PostAsync(body);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(1, await CountAsync("ingest_batch", host));
        Assert.Equal(1, await CountAsync("batch_series", host));
        Assert.Equal(7, await CountAsync("metric_sample", host));
    }

    [Theory]
    [InlineData(AlgorithmId.Swing)]
    [InlineData(AlgorithmId.Deadband)]
    [InlineData(AlgorithmId.Gorilla)]
    public async Task ZeroSeriesBatch_Returns202_UpdatesLastSeenAndWritesNoSamples(AlgorithmId algorithm)
    {
        var host = await backend.CreateHostAsync();
        var body = TestBatches.Optimized(host, algorithm);

        var response = await PostAsync(body);

        Assert.Equal(ProtocolConstants.HeaderSize, body.Length);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(1, await CountAsync("ingest_batch", host));
        Assert.Equal(0, await CountAsync("metric_sample", host));
        Assert.Equal(0, await CountAsync("metric_series", host));
        Assert.Equal(0, await CountAsync("batch_series", host));
        Assert.True(await backend.ScalarAsync<bool>(
            "SELECT last_seen_at IS NOT NULL FROM app.host WHERE id = @h", ("h", host)));
    }

    [Fact]
    public async Task ArchivedHost_Returns400_AndStoresNothing()
    {
        var host = await backend.CreateHostAsync("Archived");

        var response = await PostAsync(TestBatches.Optimized(host, AlgorithmId.Swing, new OptimizedSeries(MetricKind.CpuUsage, Knots)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("unknown_host", await ProblemCodeAsync(response));
        Assert.Equal(0, await CountAsync("ingest_batch", host));
    }

    [Theory]
    [InlineData("bad magic", "bad_magic")]
    [InlineData("unsupported version", "unsupported_version")]
    [InlineData("unknown algorithm", "unknown_algorithm")]
    [InlineData("raw algorithm", "unsupported_algorithm")]
    [InlineData("empty body", "envelope_too_short")]
    [InlineData("truncated section", "truncated_section")]
    [InlineData("truncated stream", "stream_beyond_body")]
    [InlineData("trailing bytes", "trailing_bytes")]
    [InlineData("unknown metric kind", "unknown_metric_kind")]
    [InlineData("anchor count above knots", "invalid_anchor_count")]
    [InlineData("zero knots", "invalid_series")]
    [InlineData("pass-through with epsilon", "invalid_series")]
    [InlineData("knot count above the stream", "invalid_stream")]
    [InlineData("knot count below the stream", "invalid_stream")]
    [InlineData("stream shorter than a knot", "invalid_stream")]
    [InlineData("negative timestamp", "invalid_timestamp")]
    [InlineData("nan value", "non_finite_value")]
    [InlineData("infinite value", "non_finite_value")]
    [InlineData("decreasing knots", "non_monotonic_timestamps")]
    [InlineData("three equal timestamps", "non_monotonic_timestamps")]
    [InlineData("marker with another value", "invalid_run_marker")]
    [InlineData("duplicate series", "duplicate_series")]
    public async Task InvalidPayload_Returns400WithCode_AndStoresNothing(string scenario, string expectedCode)
    {
        var host = await backend.CreateHostAsync();
        var body = Mutate(scenario, host);

        var response = await PostAsync(body, asHost: host);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(expectedCode, await ProblemCodeAsync(response));
        Assert.Equal(0, await CountAsync("ingest_batch", host));
        Assert.Equal(0, await CountAsync("metric_series", host));
        Assert.Equal(0, await CountAsync("metric_sample", host));
    }

    private static byte[] Mutate(string scenario, Guid host)
    {
        byte[] OneSeries(params MetricPoint[] knots) =>
            TestBatches.Optimized(host, AlgorithmId.Swing, new OptimizedSeries(MetricKind.CpuUsage, knots));

        // The last knot differs in time and value, so it takes far more than the padding of the stream.
        var body = OneSeries(new(S, 10), new(S, 10), new(S + 4, 20), new(S + 6, 21.5));
        var section = TestBatches.SectionOffset;
        switch (scenario)
        {
            case "bad magic": body[0] = (byte)'X'; return body;
            case "unsupported version": body[2] = ProtocolConstants.Version + 1; return body;
            case "unknown algorithm": body[3] = (byte)AlgorithmId.Gorilla + 1; return body;
            case "raw algorithm": body[3] = (byte)AlgorithmId.Raw; return body;
            case "empty body": return [];
            case "truncated section": return body[..(section + 3)];
            case "truncated stream": return body[..^1];
            case "trailing bytes": return [.. body, 0];
            case "unknown metric kind": body[section] = 9; return body;
            case "anchor count above knots":
                BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(section + 9), 5);
                return body;
            case "zero knots":
                BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(section + 7), 0);
                return body;
            case "pass-through with epsilon": body[3] = (byte)AlgorithmId.Gorilla; return body;
            case "knot count above the stream":
                BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(section + 7), 200);
                return body;
            case "knot count below the stream":
                BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(section + 7), 3);
                return body;
            case "stream shorter than a knot":
                BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(section + 7), 1);
                BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(section + 11), 15);
                return body[..(TestBatches.StreamOffset + 15)];
            case "negative timestamp": body[TestBatches.StreamOffset] |= 0x80; return body;
            case "nan value": return OneSeries(new(S, 10), new(S, 10), new(S + 1, double.NaN));
            case "infinite value": return OneSeries(new MetricPoint(S, double.PositiveInfinity));
            case "decreasing knots": return OneSeries(new(S + 5, 1), new(S + 5, 1), new(S + 3, 2));
            case "three equal timestamps": return OneSeries(new(S, 1), new(S, 1), new(S, 1));
            case "marker with another value": return OneSeries(new(S, 1), new(S, 2));
            case "duplicate series":
                return TestBatches.Optimized(
                    host,
                    AlgorithmId.Swing,
                    new OptimizedSeries(MetricKind.CpuUsage, Knots),
                    new OptimizedSeries(MetricKind.CpuUsage, Knots));
            default: throw new ArgumentOutOfRangeException(nameof(scenario), scenario, null);
        }
    }

    [Theory]
    [InlineData(6)]
    [InlineData(3)]
    public async Task BatchStartingAtOrBeforeTheStoredLastKnot_Returns400_AndRollsBack(int offset)
    {
        var host = await backend.CreateHostAsync();
        await PostAsync(TestBatches.Optimized(host, AlgorithmId.Swing, new OptimizedSeries(MetricKind.CpuUsage, Knots)));
        MetricPoint[] late = [new(S + offset, 1), new(S + offset, 1), new(S + 30, 2)];

        var response = await PostAsync(TestBatches.Optimized(host, AlgorithmId.Swing, new OptimizedSeries(MetricKind.CpuUsage, late)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("non_monotonic_batch", await ProblemCodeAsync(response));
        Assert.Equal(1, await CountAsync("ingest_batch", host));
        Assert.Equal(7, await CountAsync("metric_sample", host));
        Assert.Equal(1, await CountAsync("batch_series", host));
    }

    [Fact]
    public async Task RejectedSeries_RollsBackTheSeriesStoredBeforeIt()
    {
        var host = await backend.CreateHostAsync();
        MetricPoint[] bad = [new(S + 5, 1), new(S + 4, 2)];

        var response = await PostAsync(TestBatches.Optimized(
            host,
            AlgorithmId.Swing,
            new OptimizedSeries(MetricKind.CpuUsage, Knots),
            new OptimizedSeries(MetricKind.MemUsed, bad)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("non_monotonic_timestamps", await ProblemCodeAsync(response));
        Assert.Equal(0, await CountAsync("ingest_batch", host));
        Assert.Equal(0, await CountAsync("metric_sample", host));
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData(null)]
    public async Task WrongContentType_Returns415(string? contentType)
    {
        var host = await backend.CreateHostAsync();
        var body = TestBatches.Optimized(host, AlgorithmId.Swing, new OptimizedSeries(MetricKind.CpuUsage, Knots));

        var response = await PostAsync(body, contentType);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(0, await CountAsync("ingest_batch", host));
    }

    [Fact]
    public async Task BodyOverOneMebibyte_Returns413()
    {
        // An authenticated agent: the envelope header names a host with a token.
        var host = await backend.CreateHostAsync();
        var body = new byte[1024 * 1024 + 1];
        TestBatches.OneSeries(host).AsSpan(0, ProtocolConstants.HeaderSize).CopyTo(body);

        var response = await PostAsync(body);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task OtherVerbs_AreNotAllowed()
    {
        var response = await backend.Client.GetAsync(Path);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }
}

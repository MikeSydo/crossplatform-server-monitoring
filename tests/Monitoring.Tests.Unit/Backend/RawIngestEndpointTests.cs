using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Tests.Unit.Backend;

[Collection(BackendCollection.Name)]
public class RawIngestEndpointTests(BackendFixture backend)
{
    private const string Path = "/api/agent/batches/raw";

    private Task<HttpResponseMessage> PostAsync(byte[] body, string? contentType = "application/octet-stream")
    {
        var content = new ByteArrayContent(body);
        if (contentType is not null)
        {
            content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        }

        return backend.Client.PostAsync(Path, content);
    }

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

    [Fact]
    public async Task ValidBatch_Returns202_AndStoresSamplesCountersAndLastSeen()
    {
        var host = await backend.CreateHostAsync();
        var cpu = TestBatches.Points(TestBatches.Start, 10, 10);
        var rx = TestBatches.Points(TestBatches.Start, 5, 1000);
        var body = TestBatches.Raw(host, (MetricKind.CpuUsage, cpu), (MetricKind.NetRx, rx));

        var response = await PostAsync(body);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(15, await CountAsync("metric_sample", host));
        Assert.Equal(2, await CountAsync("metric_series", host));
        Assert.Equal(2, await CountAsync("batch_series", host));

        Assert.Equal(body.Length, await backend.ScalarAsync<int>(
            "SELECT payload_bytes FROM telemetry.ingest_batch WHERE host_id = @h", ("h", host)));
        Assert.Equal((short)0, await backend.ScalarAsync<short>(
            "SELECT algorithm_id FROM telemetry.ingest_batch WHERE host_id = @h", ("h", host)));
        Assert.Equal((short)1, await backend.ScalarAsync<short>(
            "SELECT protocol_version FROM telemetry.ingest_batch WHERE host_id = @h", ("h", host)));
        Assert.Equal(TestBatches.Start, await backend.ScalarAsync<long>(
            "SELECT extract(epoch FROM first_ts)::bigint FROM telemetry.ingest_batch WHERE host_id = @h", ("h", host)));
        Assert.Equal(TestBatches.Start + 9, await backend.ScalarAsync<long>(
            "SELECT extract(epoch FROM last_ts)::bigint FROM telemetry.ingest_batch WHERE host_id = @h", ("h", host)));

        const string counters = """
            SELECT raw_point_count, knot_count, anchor_count, encoded_bytes, epsilon
            FROM telemetry.batch_series b
            JOIN telemetry.metric_series m ON m.id = b.series_id
            WHERE m.host_id = @h AND m.metric_kind_id = @k
            """;
        await using (var command = backend.DataSource.CreateCommand(counters))
        {
            command.Parameters.AddWithValue("h", host);
            command.Parameters.AddWithValue("k", (short)MetricKind.CpuUsage);
            await using var reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal(10, reader.GetInt32(0));
            Assert.Equal(10, reader.GetInt32(1));
            Assert.Equal(0, reader.GetInt32(2));
            Assert.Equal(160, reader.GetInt32(3));
            Assert.Equal(0d, reader.GetDouble(4));
        }

        Assert.True(await backend.ScalarAsync<bool>(
            "SELECT last_seen_at IS NOT NULL FROM app.host WHERE id = @h", ("h", host)));
        Assert.Equal(TestBatches.Start + 4, await backend.ScalarAsync<long>(
            "SELECT extract(epoch FROM last_knot_ts)::bigint FROM telemetry.metric_series WHERE host_id = @h AND metric_kind_id = @k",
            ("h", host), ("k", (short)MetricKind.NetRx)));
    }

    [Fact]
    public async Task ValidBatch_StoresValuesExactlyAsKnots()
    {
        var host = await backend.CreateHostAsync();
        var points = TestBatches.Points(TestBatches.Start, 6, 12.5);
        await PostAsync(TestBatches.Raw(host, (MetricKind.MemUsed, points)));

        const string sql = """
            SELECT extract(epoch FROM s.ts)::bigint, s.value, s.kind
            FROM telemetry.metric_sample s JOIN telemetry.metric_series m ON m.id = s.series_id
            WHERE m.host_id = @h ORDER BY s.ts
            """;
        await using var command = backend.DataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("h", host);
        await using var reader = await command.ExecuteReaderAsync();
        foreach (var expected in points)
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal(expected.Timestamp, reader.GetInt64(0));
            Assert.Equal(expected.Value, reader.GetDouble(1));
            Assert.Equal((short)1, reader.GetInt16(2));
        }

        Assert.False(await reader.ReadAsync());
    }

    [Fact]
    public async Task ConsecutiveBatches_ReuseTheSeriesAndAdvanceItsLastKnot()
    {
        var host = await backend.CreateHostAsync();

        var first = await PostAsync(TestBatches.Raw(host, (MetricKind.CpuUsage, TestBatches.Points(TestBatches.Start, 5, 1))));
        var second = await PostAsync(TestBatches.Raw(host, (MetricKind.CpuUsage, TestBatches.Points(TestBatches.Start + 5, 5, 2))));

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
        Assert.Equal(1, await CountAsync("metric_series", host));
        Assert.Equal(2, await CountAsync("batch_series", host));
        Assert.Equal(10, await CountAsync("metric_sample", host));
        Assert.Equal(TestBatches.Start + 9, await backend.ScalarAsync<long>(
            "SELECT extract(epoch FROM last_knot_ts)::bigint FROM telemetry.metric_series WHERE host_id = @h", ("h", host)));
    }

    [Fact]
    public async Task DuplicateBatchId_Returns200_AndWritesNothingElse()
    {
        var host = await backend.CreateHostAsync();
        var body = TestBatches.OneSeries(host);

        var first = await PostAsync(body);
        var second = await PostAsync(body);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(1, await CountAsync("ingest_batch", host));
        Assert.Equal(1, await CountAsync("batch_series", host));
        Assert.Equal(10, await CountAsync("metric_sample", host));
    }

    [Fact]
    public async Task ZeroSeriesBatch_Returns202_UpdatesLastSeenAndWritesNoSamples()
    {
        var host = await backend.CreateHostAsync();
        var body = TestBatches.Raw(host);

        var response = await PostAsync(body);

        Assert.Equal(ProtocolConstants.HeaderSize, body.Length);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(1, await CountAsync("ingest_batch", host));
        Assert.Equal(0, await CountAsync("metric_sample", host));
        Assert.Equal(0, await CountAsync("metric_series", host));
        Assert.Equal(0, await CountAsync("batch_series", host));
        Assert.Equal(body.Length, await backend.ScalarAsync<int>(
            "SELECT payload_bytes FROM telemetry.ingest_batch WHERE host_id = @h", ("h", host)));
        Assert.True(await backend.ScalarAsync<bool>(
            "SELECT first_ts IS NULL AND last_ts IS NULL FROM telemetry.ingest_batch WHERE host_id = @h", ("h", host)));
        Assert.True(await backend.ScalarAsync<bool>(
            "SELECT last_seen_at IS NOT NULL FROM app.host WHERE id = @h", ("h", host)));
    }

    [Fact]
    public async Task UnknownHost_Returns400()
    {
        var response = await PostAsync(TestBatches.OneSeries(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("unknown_host", await ProblemCodeAsync(response));
    }

    [Fact]
    public async Task ArchivedHost_Returns400_AndStoresNothing()
    {
        var host = await backend.CreateHostAsync("Archived");

        var response = await PostAsync(TestBatches.OneSeries(host));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("unknown_host", await ProblemCodeAsync(response));
        Assert.Equal(0, await CountAsync("ingest_batch", host));
    }

    [Theory]
    [InlineData("bad magic", "bad_magic")]
    [InlineData("unsupported version", "unsupported_version")]
    [InlineData("unknown algorithm", "unknown_algorithm")]
    [InlineData("swing algorithm", "unsupported_algorithm")]
    [InlineData("empty body", "envelope_too_short")]
    [InlineData("truncated section", "truncated_section")]
    [InlineData("truncated stream", "stream_beyond_body")]
    [InlineData("trailing bytes", "trailing_bytes")]
    [InlineData("unknown metric kind", "unknown_metric_kind")]
    [InlineData("count mismatch", "invalid_series")]
    [InlineData("non zero epsilon", "invalid_series")]
    [InlineData("non zero anchor count", "invalid_series")]
    [InlineData("anchor count above knots", "invalid_anchor_count")]
    [InlineData("repeated timestamp", "non_monotonic_timestamps")]
    [InlineData("nan value", "non_finite_value")]
    [InlineData("negative timestamp", "invalid_timestamp")]
    [InlineData("duplicate series", "duplicate_series")]
    public async Task InvalidPayload_Returns400WithCode_AndStoresNothing(string scenario, string expectedCode)
    {
        var host = await backend.CreateHostAsync();
        var body = Mutate(scenario, host);

        var response = await PostAsync(body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(expectedCode, await ProblemCodeAsync(response));
        Assert.Equal(0, await CountAsync("ingest_batch", host));
        Assert.Equal(0, await CountAsync("metric_sample", host));
    }

    private static byte[] Mutate(string scenario, Guid host)
    {
        var body = TestBatches.OneSeries(host);
        switch (scenario)
        {
            case "bad magic": body[0] = (byte)'X'; return body;
            case "unsupported version": body[2] = ProtocolConstants.Version + 1; return body;
            case "unknown algorithm": body[3] = (byte)AlgorithmId.Gorilla + 1; return body;
            case "swing algorithm": body[3] = (byte)AlgorithmId.Swing; return body;
            case "empty body": return [];
            case "truncated section": return body[..(TestBatches.SectionOffset + 3)];
            case "truncated stream": return body[..^1];
            case "trailing bytes": return [.. body, 0];
            case "unknown metric kind": body[TestBatches.SectionOffset] = 9; return body;
            case "count mismatch":
                BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(TestBatches.SectionOffset + 5), 11);
                return body;
            case "non zero epsilon":
                BinaryPrimitives.WriteSingleLittleEndian(body.AsSpan(TestBatches.SectionOffset + 1), 1f);
                return body;
            case "non zero anchor count":
                BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(TestBatches.SectionOffset + 9), 1);
                return body;
            case "anchor count above knots":
                BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(TestBatches.SectionOffset + 9), 11);
                return body;
            case "repeated timestamp":
                BinaryPrimitives.WriteInt64LittleEndian(
                    body.AsSpan(TestBatches.StreamOffset + ProtocolConstants.RawPointSize), TestBatches.Start);
                return body;
            case "nan value":
                BinaryPrimitives.WriteDoubleLittleEndian(body.AsSpan(TestBatches.StreamOffset + 8), double.NaN);
                return body;
            case "negative timestamp":
                BinaryPrimitives.WriteInt64LittleEndian(body.AsSpan(TestBatches.StreamOffset), -1);
                return body;
            case "duplicate series":
                return TestBatches.Raw(
                    host,
                    (MetricKind.CpuUsage, TestBatches.Points(TestBatches.Start, 3, 1)),
                    (MetricKind.CpuUsage, TestBatches.Points(TestBatches.Start, 3, 2)));
            default: throw new ArgumentOutOfRangeException(nameof(scenario), scenario, null);
        }
    }

    [Fact]
    public async Task BatchStartingBeforeTheStoredLastPoint_Returns400_AndRollsBack()
    {
        var host = await backend.CreateHostAsync();
        await PostAsync(TestBatches.Raw(host, (MetricKind.CpuUsage, TestBatches.Points(TestBatches.Start, 10, 1))));

        var response = await PostAsync(TestBatches.Raw(host, (MetricKind.CpuUsage, TestBatches.Points(TestBatches.Start + 5, 10, 2))));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("non_monotonic_batch", await ProblemCodeAsync(response));
        Assert.Equal(1, await CountAsync("ingest_batch", host));
        Assert.Equal(10, await CountAsync("metric_sample", host));
        Assert.Equal(1, await CountAsync("batch_series", host));
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("text/plain")]
    [InlineData(null)]
    public async Task WrongContentType_Returns415(string? contentType)
    {
        var host = await backend.CreateHostAsync();

        var response = await PostAsync(TestBatches.OneSeries(host), contentType);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(0, await CountAsync("ingest_batch", host));
    }

    [Fact]
    public async Task BodyOverOneMebibyte_Returns413()
    {
        var response = await PostAsync(new byte[1024 * 1024 + 1]);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task OtherVerbs_AreNotAllowed()
    {
        var response = await backend.Client.GetAsync(Path);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }
}

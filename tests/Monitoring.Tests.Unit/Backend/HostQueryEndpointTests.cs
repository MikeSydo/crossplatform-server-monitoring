using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Monitoring.Shared.Contracts;

namespace Monitoring.Tests.Unit.Backend;

[Collection(BackendCollection.Name)]
public class HostQueryEndpointTests(BackendFixture backend)
{
    private async Task<Guid> CreateWithLastSeenAsync(string status, TimeSpan? age)
    {
        var id = await backend.CreateHostAsync(status);
        await using var command = backend.DataSource.CreateCommand("UPDATE app.host SET last_seen_at = @seen WHERE id = @id");
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("seen", age is null ? DBNull.Value : DateTimeOffset.UtcNow - age.Value);
        await command.ExecuteNonQueryAsync();
        return id;
    }

    private async Task<HostSummary?> FindAsync(Guid id)
    {
        var hosts = await backend.Client.GetFromJsonAsync<List<HostSummary>>("/api/hosts");
        return hosts!.SingleOrDefault(h => h.Id == id);
    }

    private Task<HttpResponseMessage> DeleteHostAsync(Guid id, string confirmationName)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/hosts/{id}")
        {
            Content = JsonContent.Create(new { confirmationName })
        };
        return backend.Client.SendAsync(request);
    }

    private Task<HttpResponseMessage> DeleteHostAsync(Guid id) =>
        backend.Client.DeleteAsync($"/api/hosts/{id}");

    private Task<HttpResponseMessage> PostEmptyBatchAsync(Guid id)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/agent/batches")
        {
            Content = new ByteArrayContent([])
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", backend.TokenFor(id));
        return backend.Client.SendAsync(request);
    }

    private async Task SeedTelemetryAsync(Guid hostId, DateTimeOffset? sampleTimestamp = null)
    {
        var batchId = await backend.ScalarAsync<long>(
            """
            INSERT INTO telemetry.ingest_batch
                (host_id, batch_uid, protocol_version, algorithm_id, payload_bytes, received_at)
            VALUES (@host, @batch, 1, 1, 16, now())
            RETURNING id
            """,
            ("host", hostId), ("batch", Guid.NewGuid()));
        var seriesId = await backend.ScalarAsync<int>(
            """
            INSERT INTO telemetry.metric_series (host_id, metric_kind_id, instance, created_at)
            VALUES (@host, 1, '', now())
            RETURNING id
            """,
            ("host", hostId));

        await using (var command = backend.DataSource.CreateCommand(
            "INSERT INTO telemetry.metric_sample (series_id, ts, value, kind) VALUES (@series, @timestamp, 42, 0)"))
        {
            command.Parameters.AddWithValue("series", seriesId);
            command.Parameters.AddWithValue("timestamp", sampleTimestamp ?? DateTimeOffset.UtcNow);
            await command.ExecuteNonQueryAsync();
        }

        await using (var command = backend.DataSource.CreateCommand(
            """
            INSERT INTO telemetry.batch_series
                (series_id, batch_id, epsilon, raw_point_count, knot_count, anchor_count, encoded_bytes)
            VALUES (@series, @batch, 0.5, 1, 1, 0, 10)
            """))
        {
            command.Parameters.AddWithValue("series", seriesId);
            command.Parameters.AddWithValue("batch", batchId);
            await command.ExecuteNonQueryAsync();
        }
    }

    private async Task CompressTelemetryChunkAsync(DateTimeOffset sampleTimestamp)
    {
        await using var command = backend.DataSource.CreateCommand(
            """
            SELECT compress_chunk(format('%I.%I', chunk_schema, chunk_name)::regclass)::text
            FROM timescaledb_information.chunks
            WHERE hypertable_schema = 'telemetry'
              AND hypertable_name = 'metric_sample'
              AND range_start <= @timestamp
              AND range_end > @timestamp
            """);
        command.Parameters.AddWithValue("timestamp", sampleTimestamp);
        Assert.NotNull(await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task List_ComputesOnlineAndOffline_FromLastSeen()
    {
        var online = await CreateWithLastSeenAsync("Active", TimeSpan.FromSeconds(30));
        var offline = await CreateWithLastSeenAsync("Active", TimeSpan.FromSeconds(600));
        var never = await CreateWithLastSeenAsync("Active", null);

        Assert.Equal("Online", (await FindAsync(online))!.Status);
        Assert.Equal("Offline", (await FindAsync(offline))!.Status);
        Assert.Equal("Offline", (await FindAsync(never))!.Status);
    }

    [Fact]
    public async Task List_KeepsPendingAndRevoked_AndHidesArchived()
    {
        var pending = await CreateWithLastSeenAsync("Pending", null);
        var revoked = await CreateWithLastSeenAsync("Revoked", TimeSpan.FromSeconds(5));
        var archived = await CreateWithLastSeenAsync("Archived", TimeSpan.FromSeconds(5));

        Assert.Equal("Pending", (await FindAsync(pending))!.Status);
        Assert.Equal("Revoked", (await FindAsync(revoked))!.Status);
        Assert.Null(await FindAsync(archived));
    }

    [Fact]
    public async Task Detail_ReturnsTheHost()
    {
        var id = await CreateWithLastSeenAsync("Active", TimeSpan.FromSeconds(10));

        var detail = await backend.Client.GetFromJsonAsync<HostDetail>($"/api/hosts/{id}");

        Assert.Equal(id, detail!.Id);
        Assert.Equal("Online", detail.Status);
    }

    [Fact]
    public async Task Detail_UnknownOrArchivedHost_Returns404()
    {
        var archived = await CreateWithLastSeenAsync("Archived", null);

        foreach (var id in new[] { Guid.NewGuid(), archived })
        {
            var response = await backend.Client.GetAsync($"/api/hosts/{id}");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("host_not_found", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task ReadEndpoints_AreNotMappedOutsideDevelopment()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Default", backend.ConnectionString);
        });
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/hosts")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/hosts/{Guid.NewGuid()}/metrics/latest")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/hosts/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/healthz")).StatusCode);
    }

    [Fact]
    public async Task Archive_MarksHostArchived_AndExcludesFromReads()
    {
        var id = await CreateWithLastSeenAsync("Active", TimeSpan.FromSeconds(10));

        var response = await backend.Client.PostAsync($"/api/hosts/{id}/archive", null);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        Assert.Null(await FindAsync(id));
        var detailResponse = await backend.Client.GetAsync($"/api/hosts/{id}");
        Assert.Equal(HttpStatusCode.NotFound, detailResponse.StatusCode);
    }

    [Fact]
    public async Task Delete_PendingHost_Succeeds()
    {
        var createResponse = await backend.Client.PostAsJsonAsync("/api/hosts", new CreateHostRequest("delete-test"));
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = (await createResponse.Content.ReadFromJsonAsync<CreateHostResponse>())!;

        var deleteResponse = await DeleteHostAsync(created.HostId, "delete-test");
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        Assert.Null(await FindAsync(created.HostId));
        Assert.Equal(0, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM app.enrollment_code WHERE host_id = @id", ("id", created.HostId)));
    }

    [Theory]
    [InlineData("Pending", 0)]
    [InlineData("Active", 30)]
    [InlineData("Active", 600)]
    [InlineData("Revoked", 0)]
    [InlineData("Archived", 0)]
    public async Task Delete_HostOfAnyStatus_PurgesAllDataAndInvalidatesToken(string status, int lastSeenSecondsAgo)
    {
        var id = await CreateWithLastSeenAsync(status, TimeSpan.FromSeconds(lastSeenSecondsAgo));
        var confirmationName = await backend.ScalarAsync<string>(
            "SELECT display_name FROM app.host WHERE id = @id", ("id", id));
        await SeedTelemetryAsync(id);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostEmptyBatchAsync(id)).StatusCode);

        var deleteResponse = await DeleteHostAsync(id, confirmationName!);
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        Assert.Equal(0, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM app.host WHERE id = @id", ("id", id)));
        Assert.Equal(0, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM app.enrollment_code WHERE host_id = @id", ("id", id)));
        Assert.Equal(0, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM app.agent_credential WHERE host_id = @id", ("id", id)));
        Assert.Equal(0, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM telemetry.metric_sample s JOIN telemetry.metric_series m ON m.id = s.series_id WHERE m.host_id = @id",
            ("id", id)));
        Assert.Equal(0, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM telemetry.batch_series b JOIN telemetry.metric_series m ON m.id = b.series_id WHERE m.host_id = @id",
            ("id", id)));
        Assert.Equal(0, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM telemetry.ingest_batch WHERE host_id = @id", ("id", id)));
        Assert.Equal(0, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM telemetry.metric_series WHERE host_id = @id", ("id", id)));

        var ingestResponse = await PostEmptyBatchAsync(id);
        Assert.Equal(HttpStatusCode.Unauthorized, ingestResponse.StatusCode);
    }

    [Fact]
    public async Task Delete_CompressedTelemetryChunk_Succeeds()
    {
        var id = await backend.CreateHostAsync("Active");
        var confirmationName = await backend.ScalarAsync<string>(
            "SELECT display_name FROM app.host WHERE id = @id", ("id", id));
        var sampleTimestamp = DateTimeOffset.UtcNow.AddDays(-10);
        await SeedTelemetryAsync(id, sampleTimestamp);
        await CompressTelemetryChunkAsync(sampleTimestamp);

        var deleteResponse = await DeleteHostAsync(id, confirmationName!);

        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
        Assert.Equal(0, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM telemetry.metric_sample s JOIN telemetry.metric_series m ON m.id = s.series_id WHERE m.host_id = @id",
            ("id", id)));
    }

    [Fact]
    public async Task Delete_WrongConfirmationName_DoesNotDeleteHostOrCredentials()
    {
        var id = await backend.CreateHostAsync("Active");

        var response = await DeleteHostAsync(id, "another-host");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("host_confirmation_mismatch",
            (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.NotNull(await backend.ScalarAsync<Guid?>("SELECT id FROM app.host WHERE id = @id", ("id", id)));
        Assert.Equal(1, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM app.agent_credential WHERE host_id = @id", ("id", id)));
    }

    [Fact]
    public async Task Delete_MissingConfirmationName_ReturnsBadRequest()
    {
        var id = await backend.CreateHostAsync("Pending");

        var response = await DeleteHostAsync(id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_request",
            (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.NotNull(await backend.ScalarAsync<Guid?>("SELECT id FROM app.host WHERE id = @id", ("id", id)));
    }

    [Fact]
    public async Task List_ArchivedOnly_ReturnsOnlyArchivedHosts()
    {
        var active = await CreateWithLastSeenAsync("Active", TimeSpan.FromSeconds(10));
        var archived = await CreateWithLastSeenAsync("Archived", null);

        var archivedList = await backend.Client.GetFromJsonAsync<List<HostSummary>>("/api/hosts?archived=true");
        Assert.Contains(archivedList!, h => h.Id == archived);
        Assert.DoesNotContain(archivedList!, h => h.Id == active);
    }

    [Fact]
    public async Task Unarchive_RestoresArchivedHost()
    {
        var id = await CreateWithLastSeenAsync("Archived", null);

        var unarchiveResponse = await backend.Client.PostAsync($"/api/hosts/{id}/unarchive", null);
        Assert.Equal(HttpStatusCode.NoContent, unarchiveResponse.StatusCode);

        var activeList = await backend.Client.GetFromJsonAsync<List<HostSummary>>("/api/hosts");
        Assert.Contains(activeList!, h => h.Id == id);
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Monitoring.Backend.Auth;
using Monitoring.Shared.Contracts;
using Monitoring.Shared.Metrics;

namespace Monitoring.Tests.Unit.Backend;

/// <summary>Host creation, enrollment, re-enrollment, and secret handling (tasks 2.8 and 2.11).</summary>
[Collection(BackendCollection.Name)]
public class EnrollmentEndpointTests(BackendFixture backend)
{
    private async Task<CreateHostResponse> CreateHostAsync(string name = "enroll-test")
    {
        var response = await backend.Client.PostAsJsonAsync("/api/hosts", new CreateHostRequest(name));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreateHostResponse>())!;
    }

    private Task<HttpResponseMessage> EnrollAsync(string code) =>
        backend.Client.PostAsJsonAsync(
            "/api/agent/enroll", new EnrollRequest(code, "web-01", "Linux", "Ubuntu 24.04", "1.0.0"));

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();

    private async Task<HttpStatusCode> IngestAsync(Guid hostId, string token, long start)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/agent/batches/raw")
        {
            Content = new ByteArrayContent(TestBatches.Raw(hostId, (MetricKind.CpuUsage, TestBatches.Points(start, 5, 1)))),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (await backend.Client.SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task CreateHost_ReturnsAPendingHostAndAOneTimeCode_StoredOnlyAsAHash()
    {
        var created = await CreateHostAsync();

        Assert.Equal("Pending", await backend.ScalarAsync<string>("SELECT status FROM app.host WHERE id = @h", ("h", created.HostId)));
        Assert.InRange(created.ExpiresAt - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(29), TimeSpan.FromMinutes(31));
        var stored = await backend.ScalarAsync<byte[]>(
            "SELECT code_hash FROM app.enrollment_code WHERE host_id = @h", ("h", created.HostId));
        Assert.Equal(SecretHasher.Hash(created.EnrollmentCode), stored);
        Assert.NotEqual(Encoding.UTF8.GetBytes(created.EnrollmentCode), stored);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateHost_WithoutName_Returns400(string name)
    {
        var response = await backend.Client.PostAsJsonAsync("/api/hosts", new CreateHostRequest(name));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ValidCode_ReturnsAWorkingToken_ActivatesTheHost_AndConsumesTheCode()
    {
        var created = await CreateHostAsync();

        var response = await EnrollAsync(created.EnrollmentCode);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        var enrolled = (await response.Content.ReadFromJsonAsync<EnrollResponse>())!;
        Assert.Equal(created.HostId, enrolled.HostId);
        Assert.StartsWith(TokenFormat.Prefix, enrolled.Token);
        Assert.Equal(HttpStatusCode.Accepted, await IngestAsync(enrolled.HostId, enrolled.Token, TestBatches.Start));

        await using var command = backend.DataSource.CreateCommand(
            "SELECT status, hostname, os_family, os_version, agent_version, enrolled_at IS NOT NULL FROM app.host WHERE id = @h");
        command.Parameters.AddWithValue("h", created.HostId);
        await using (var reader = await command.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal(("Active", "web-01", "Linux", "Ubuntu 24.04", "1.0.0", true),
                (reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetBoolean(5)));
        }

        Assert.Equal(1, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM app.enrollment_code WHERE host_id = @h AND used_at IS NOT NULL", ("h", created.HostId)));
        Assert.True(TokenFormat.TryParse(enrolled.Token, out var credentialId, out var secret));
        Assert.Equal(SecretHasher.Hash(secret), await backend.ScalarAsync<byte[]>(
            "SELECT secret_hash FROM app.agent_credential WHERE id = @id", ("id", credentialId)));
    }

    [Fact]
    public async Task UsedCode_Returns400()
    {
        var created = await CreateHostAsync();
        Assert.Equal(HttpStatusCode.OK, (await EnrollAsync(created.EnrollmentCode)).StatusCode);

        var second = await EnrollAsync(created.EnrollmentCode);

        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.Equal("enrollment_code_invalid", await ProblemCodeAsync(second));
        Assert.Equal(1, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM app.agent_credential WHERE host_id = @h", ("h", created.HostId)));
    }

    [Fact]
    public async Task ExpiredCode_Returns400_AndLeavesTheHostPending()
    {
        var created = await CreateHostAsync();
        await using (var command = backend.DataSource.CreateCommand(
            "UPDATE app.enrollment_code SET expires_at = now() - interval '1 second' WHERE host_id = @h"))
        {
            command.Parameters.AddWithValue("h", created.HostId);
            await command.ExecuteNonQueryAsync();
        }

        var response = await EnrollAsync(created.EnrollmentCode);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("enrollment_code_invalid", await ProblemCodeAsync(response));
        Assert.Equal("Pending", await backend.ScalarAsync<string>("SELECT status FROM app.host WHERE id = @h", ("h", created.HostId)));
    }

    [Theory]
    [InlineData("unknown-code")]
    [InlineData("")]
    public async Task UnknownOrEmptyCode_Returns400(string code)
    {
        var response = await EnrollAsync(code);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ConcurrentRedeems_OfOneCode_CreateExactlyOneCredential()
    {
        var created = await CreateHostAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => EnrollAsync(created.EnrollmentCode)));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest));
        Assert.Equal(1, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM app.agent_credential WHERE host_id = @h", ("h", created.HostId)));
    }

    [Fact]
    public async Task ReEnrollment_AfterRevocation_KeepsTheHostId_AndOnlyTheNewTokenWorks()
    {
        var created = await CreateHostAsync();
        var first = (await (await EnrollAsync(created.EnrollmentCode)).Content.ReadFromJsonAsync<EnrollResponse>())!;
        Assert.Equal(HttpStatusCode.NoContent, (await backend.Client.PostAsync($"/api/hosts/{created.HostId}/revoke", null)).StatusCode);

        var codeResponse = await backend.Client.PostAsync($"/api/hosts/{created.HostId}/enrollment-codes", null);
        Assert.Equal(HttpStatusCode.Created, codeResponse.StatusCode);
        var code = (await codeResponse.Content.ReadFromJsonAsync<EnrollmentCodeResponse>())!;
        var second = (await (await EnrollAsync(code.EnrollmentCode)).Content.ReadFromJsonAsync<EnrollResponse>())!;

        Assert.Equal(created.HostId, second.HostId);
        Assert.Equal(HttpStatusCode.Unauthorized, await IngestAsync(created.HostId, first.Token, TestBatches.Start));
        Assert.Equal(HttpStatusCode.Accepted, await IngestAsync(created.HostId, second.Token, TestBatches.Start));
        Assert.Equal("Active", await backend.ScalarAsync<string>("SELECT status FROM app.host WHERE id = @h", ("h", created.HostId)));
    }

    [Fact]
    public async Task ReEnrollment_WithoutRevocation_ReplacesTheActiveCredential()
    {
        var created = await CreateHostAsync();
        var first = (await (await EnrollAsync(created.EnrollmentCode)).Content.ReadFromJsonAsync<EnrollResponse>())!;
        Assert.Equal(HttpStatusCode.Accepted, await IngestAsync(created.HostId, first.Token, TestBatches.Start));

        var code = (await (await backend.Client.PostAsync($"/api/hosts/{created.HostId}/enrollment-codes", null))
            .Content.ReadFromJsonAsync<EnrollmentCodeResponse>())!;
        var second = (await (await EnrollAsync(code.EnrollmentCode)).Content.ReadFromJsonAsync<EnrollResponse>())!;

        Assert.Equal(HttpStatusCode.Unauthorized, await IngestAsync(created.HostId, first.Token, TestBatches.Start + 10));
        Assert.Equal(HttpStatusCode.Accepted, await IngestAsync(created.HostId, second.Token, TestBatches.Start + 10));
        Assert.Equal(1, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM app.agent_credential WHERE host_id = @h AND revoked_at IS NULL", ("h", created.HostId)));
    }

    [Fact]
    public async Task CodeForAnArchivedHost_IsRefused()
    {
        var created = await CreateHostAsync();
        await using (var command = backend.DataSource.CreateCommand("UPDATE app.host SET status = 'Archived' WHERE id = @h"))
        {
            command.Parameters.AddWithValue("h", created.HostId);
            await command.ExecuteNonQueryAsync();
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await EnrollAsync(created.EnrollmentCode)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await backend.Client.PostAsync($"/api/hosts/{created.HostId}/enrollment-codes", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await backend.Client.PostAsync($"/api/hosts/{created.HostId}/revoke", null)).StatusCode);
    }

    [Fact]
    public async Task UnknownHost_Returns404_ForNewCodeAndRevoke()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await backend.Client.PostAsync($"/api/hosts/{Guid.NewGuid()}/enrollment-codes", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await backend.Client.PostAsync($"/api/hosts/{Guid.NewGuid()}/revoke", null)).StatusCode);
    }

    [Fact]
    public async Task CodesAndTokens_NeverAppearInTheLogs()
    {
        var created = await CreateHostAsync();
        var enrolled = (await (await EnrollAsync(created.EnrollmentCode)).Content.ReadFromJsonAsync<EnrollResponse>())!;
        await IngestAsync(enrolled.HostId, enrolled.Token, TestBatches.Start);
        await IngestAsync(enrolled.HostId, enrolled.Token + "x", TestBatches.Start + 10);
        await EnrollAsync(created.EnrollmentCode);

        Assert.True(TokenFormat.TryParse(enrolled.Token, out _, out var secretSpan));
        var secret = secretSpan.ToString();
        var logs = backend.Logs.ToArray();
        Assert.NotEmpty(logs);
        Assert.DoesNotContain(logs, line => line.Contains(created.EnrollmentCode, StringComparison.Ordinal));
        Assert.DoesNotContain(logs, line => line.Contains(secret, StringComparison.Ordinal));
    }
}

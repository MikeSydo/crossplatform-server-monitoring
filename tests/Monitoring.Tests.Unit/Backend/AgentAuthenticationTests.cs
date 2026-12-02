using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Monitoring.Backend.Auth;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Tests.Unit.Backend;

/// <summary>The AgentToken scheme on both ingest endpoints (task 2.11).</summary>
[Collection(BackendCollection.Name)]
public class AgentAuthenticationTests(BackendFixture backend)
{
    public static TheoryData<string> Paths => ["/api/agent/batches", "/api/agent/batches/raw"];

    private static byte[] BodyFor(string path, Guid hostId) =>
        path.EndsWith("/raw", StringComparison.Ordinal)
            ? TestBatches.OneSeries(hostId)
            : TestBatches.Optimized(hostId, AlgorithmId.Swing, new OptimizedSeries(
                MetricKind.CpuUsage, [new(TestBatches.Start, 10), new(TestBatches.Start, 10), new(TestBatches.Start + 5, 12)]));

    private async Task<HttpResponseMessage> SendAsync(string path, byte[] body, string? authorization, string? cookie = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        return await backend.Client.SendAsync(request);
    }

    private Task<long> BatchCountAsync(Guid hostId) =>
        backend.ScalarAsync<long>("SELECT count(*) FROM telemetry.ingest_batch WHERE host_id = @h", ("h", hostId));

    [Theory]
    [MemberData(nameof(Paths))]
    public async Task ValidToken_Returns202_AndUpdatesLastUsed(string path)
    {
        var host = await backend.CreateHostAsync();

        var response = await SendAsync(path, BodyFor(path, host), $"Bearer {backend.TokenFor(host)}");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(1, await BatchCountAsync(host));
        Assert.Equal(1, await backend.ScalarAsync<long>(
            "SELECT count(*) FROM app.agent_credential WHERE host_id = @h AND last_used_at IS NOT NULL", ("h", host)));
    }

    [Theory]
    [MemberData(nameof(Paths))]
    public async Task MissingToken_Returns401_AndStoresNothing(string path)
    {
        var host = await backend.CreateHostAsync();

        var response = await SendAsync(path, BodyFor(path, host), authorization: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, await BatchCountAsync(host));
    }

    [Theory]
    [InlineData("Bearer")]
    [InlineData("Bearer not-a-token")]
    [InlineData("Bearer mst_nothex.secret")]
    [InlineData("Basic dXNlcjpwYXNz")]
    public async Task MalformedAuthorization_Returns401(string authorization)
    {
        var host = await backend.CreateHostAsync();

        var response = await SendAsync("/api/agent/batches/raw", TestBatches.OneSeries(host), authorization);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, await BatchCountAsync(host));
    }

    [Fact]
    public async Task WrongSecret_Returns401()
    {
        var host = await backend.CreateHostAsync();
        Assert.True(TokenFormat.TryParse(backend.TokenFor(host), out var credentialId, out _));
        var forged = TokenFormat.CreateToken(credentialId, out _);

        var response = await SendAsync("/api/agent/batches/raw", TestBatches.OneSeries(host), $"Bearer {forged}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, await BatchCountAsync(host));
    }

    [Fact]
    public async Task UnknownCredential_Returns401()
    {
        var host = await backend.CreateHostAsync();
        var unknown = TokenFormat.CreateToken(Guid.NewGuid(), out _);

        var response = await SendAsync("/api/agent/batches/raw", TestBatches.OneSeries(host), $"Bearer {unknown}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Paths))]
    public async Task EnvelopeHostOfAnotherHost_Returns403_AndStoresNothing(string path)
    {
        var host = await backend.CreateHostAsync();
        var other = await backend.CreateHostAsync();

        var response = await SendAsync(path, BodyFor(path, other), $"Bearer {backend.TokenFor(host)}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("host_mismatch", problem.GetProperty("code").GetString());
        Assert.Equal(0, await BatchCountAsync(host));
        Assert.Equal(0, await BatchCountAsync(other));
    }

    [Fact]
    public async Task RevokedToken_Returns401_OnTheNextRequest()
    {
        var host = await backend.CreateHostAsync();
        var token = backend.TokenFor(host);
        var first = await SendAsync("/api/agent/batches/raw", TestBatches.OneSeries(host), $"Bearer {token}");
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);

        // The first request cached the credential. Revocation must evict it.
        var revoke = await backend.Client.PostAsync($"/api/hosts/{host}/revoke", null);
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);

        var later = TestBatches.Raw(host, (MetricKind.CpuUsage, TestBatches.Points(TestBatches.Start + 100, 5, 1)));
        var second = await SendAsync("/api/agent/batches/raw", later, $"Bearer {token}");

        Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode);
        Assert.Equal(1, await BatchCountAsync(host));
        Assert.Equal("Revoked", await backend.ScalarAsync<string>("SELECT status FROM app.host WHERE id = @h", ("h", host)));
    }

    [Fact]
    public async Task UserCookie_IsNotAcceptedOnAgentRoutes()
    {
        // User authentication (GOAL.md section 5) adds the cookie scheme. Agent routes name only AgentToken, so a cookie never authenticates them.
        var host = await backend.CreateHostAsync();

        var response = await SendAsync(
            "/api/agent/batches/raw", TestBatches.OneSeries(host), authorization: null, cookie: ".AspNetCore.Cookies=CfDJ8something");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, await BatchCountAsync(host));
    }
}

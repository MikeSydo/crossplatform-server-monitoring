using System.Net;
using Microsoft.AspNetCore.Hosting;

namespace Monitoring.Tests.Unit.Backend;

[Collection(BackendCollection.Name)]
public class SpaHostingTests(BackendFixture fixture)
{
    [Fact]
    public async Task Healthz_Returns200Ok()
    {
        var response = await fixture.Client.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"status\":\"ok\"", body);
    }

    [Fact]
    public async Task UnknownApiRoute_Returns404ProblemDetails_NotHtml()
    {
        var response = await fixture.Client.GetAsync("/api/non-existent-route-9999");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task SpaFallback_ServesIndexHtml_WhenWebRootExists()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "monitoring-spa-test-" + Guid.NewGuid());
        Directory.CreateDirectory(tempDir);
        await File.WriteAllTextAsync(Path.Combine(tempDir, "index.html"), "<!doctype html><html><body>SPA</body></html>");
        try
        {
            using var factory = fixture.Factory.WithWebHostBuilder(builder => builder.UseWebRoot(tempDir));
            using var client = factory.CreateClient();

            var response = await client.GetAsync("/hosts/test-12345");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
            var content = await response.Content.ReadAsStringAsync();
            Assert.Equal("<!doctype html><html><body>SPA</body></html>", content);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}

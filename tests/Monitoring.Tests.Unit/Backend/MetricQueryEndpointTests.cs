using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Monitoring.Shared.Contracts;

namespace Monitoring.Tests.Unit.Backend;

[Collection(BackendCollection.Name)]
public class MetricQueryEndpointTests(BackendFixture backend)
{
    private static string Iso(DateTimeOffset value) => Uri.EscapeDataString(value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));

    private async Task SeedAsync(Guid host, short kindId, string instance, IEnumerable<(DateTimeOffset Ts, double Value)> samples)
    {
        int seriesId;
        await using (var command = backend.DataSource.CreateCommand(
            "INSERT INTO telemetry.metric_series (host_id, metric_kind_id, instance, created_at) VALUES (@h, @k, @i, now()) RETURNING id"))
        {
            command.Parameters.AddWithValue("h", host);
            command.Parameters.AddWithValue("k", kindId);
            command.Parameters.AddWithValue("i", instance);
            seriesId = (int)(await command.ExecuteScalarAsync())!;
        }

        foreach (var (ts, value) in samples)
        {
            await using var insert = backend.DataSource.CreateCommand(
                "INSERT INTO telemetry.metric_sample (series_id, ts, value, kind) VALUES (@s, @t, @v, 1)");
            insert.Parameters.AddWithValue("s", seriesId);
            insert.Parameters.AddWithValue("t", ts);
            insert.Parameters.AddWithValue("v", value);
            await insert.ExecuteNonQueryAsync();
        }
    }

    private static IEnumerable<(DateTimeOffset, double)> Every(DateTimeOffset start, int count, int stepSeconds, Func<int, double> value) =>
        Enumerable.Range(0, count).Select(i => (start.AddSeconds(i * stepSeconds), value(i)));

    [Fact]
    public async Task Latest_ReturnsTheLastSampleOfEachSeries()
    {
        var host = await backend.CreateHostAsync();
        var start = DateTimeOffset.UtcNow.AddMinutes(-5);
        await SeedAsync(host, 1, "", Every(start, 5, 1, i => i * 10));
        await SeedAsync(host, 5, "eth0", Every(start, 3, 1, i => 100 + i));

        var latest = await backend.Client.GetFromJsonAsync<List<LatestMetric>>($"/api/hosts/{host}/metrics/latest");

        Assert.Equal(2, latest!.Count);
        var cpu = latest.Single(m => m.Kind == "cpu.usage");
        Assert.Equal((40d, "percent", ""), (cpu.Value, cpu.Unit, cpu.Instance));
        var net = latest.Single(m => m.Kind == "net.tx");
        Assert.Equal((102d, "bytes_per_second", "eth0"), (net.Value, net.Unit, net.Instance));
    }

    [Fact]
    public async Task Latest_HostWithoutSeries_ReturnsAnEmptyList_AndUnknownHostReturns404()
    {
        var host = await backend.CreateHostAsync();

        Assert.Empty((await backend.Client.GetFromJsonAsync<List<LatestMetric>>($"/api/hosts/{host}/metrics/latest"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await backend.Client.GetAsync($"/api/hosts/{Guid.NewGuid()}/metrics/latest")).StatusCode);
    }

    [Fact]
    public async Task Series_AveragesSamplesInsideABucket()
    {
        var host = await backend.CreateHostAsync();
        var from = DateTimeOffset.UtcNow.AddMinutes(-10).AddTicks(-DateTimeOffset.UtcNow.AddMinutes(-10).Ticks % TimeSpan.TicksPerHour);
        var to = from.AddHours(1);
        await SeedAsync(host, 1, "", Every(from.AddSeconds(10), 4, 1, i => i + 1));

        // 1 h with maxPoints 2 gives 1 h wide buckets, so all four samples share one bucket.
        var series = await backend.Client.GetFromJsonAsync<MetricSeriesResponse>(
            $"/api/hosts/{host}/metrics/cpu.usage?from={Iso(from)}&to={Iso(to)}&maxPoints=2");

        Assert.Equal(3600, series!.BucketSeconds);
        var point = Assert.Single(series.Points);
        Assert.Equal(2.5, point.Value);
    }

    [Fact]
    public async Task Series_NeverExceedsMaxPoints()
    {
        var host = await backend.CreateHostAsync();
        var from = DateTimeOffset.UtcNow.AddMinutes(-30);
        await SeedAsync(host, 2, "", Every(from, 600, 3, i => i % 7));

        var series = await backend.Client.GetFromJsonAsync<MetricSeriesResponse>(
            $"/api/hosts/{host}/metrics/mem.used?from={Iso(from)}&to={Iso(from.AddMinutes(30))}&maxPoints=20");

        Assert.InRange(series!.Points.Count, 1, 20);
    }

    [Fact]
    public async Task Series_InsertsANullBreak_WhenSamplesAreMoreThan90SecondsApart()
    {
        var host = await backend.CreateHostAsync();
        var from = DateTimeOffset.UtcNow.AddMinutes(-20);
        var samples = Every(from, 5, 1, _ => 1).Concat(Every(from.AddMinutes(10), 5, 1, _ => 2));
        await SeedAsync(host, 1, "", samples);

        var series = await backend.Client.GetFromJsonAsync<MetricSeriesResponse>(
            $"/api/hosts/{host}/metrics/cpu.usage?from={Iso(from.AddSeconds(-30))}&to={Iso(from.AddMinutes(15))}&maxPoints=500");

        Assert.Equal(1, series!.Points.Count(p => p.Value is null));
        var breakIndex = series.Points.ToList().FindIndex(p => p.Value is null);
        Assert.InRange(breakIndex, 1, series.Points.Count - 2);
    }

    [Fact]
    public async Task Series_FiltersByInstance()
    {
        var host = await backend.CreateHostAsync();
        var from = DateTimeOffset.UtcNow.AddMinutes(-5);
        await SeedAsync(host, 4, "eth0", Every(from, 3, 1, _ => 10));
        await SeedAsync(host, 4, "eth1", Every(from, 3, 1, _ => 20));

        var series = await backend.Client.GetFromJsonAsync<MetricSeriesResponse>(
            $"/api/hosts/{host}/metrics/net.rx?instance=eth1&from={Iso(from.AddSeconds(-1))}&to={Iso(from.AddMinutes(1))}&maxPoints=10");

        Assert.Equal("eth1", series!.Instance);
        Assert.All(series.Points, p => Assert.Equal(20, p.Value));
        Assert.Equal(HttpStatusCode.NotFound, (await backend.Client.GetAsync($"/api/hosts/{host}/metrics/net.rx?instance=eth9")).StatusCode);
    }

    [Fact]
    public async Task Series_UnknownHostOrSeries_Returns404()
    {
        var host = await backend.CreateHostAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await backend.Client.GetAsync($"/api/hosts/{host}/metrics/cpu.usage")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await backend.Client.GetAsync($"/api/hosts/{Guid.NewGuid()}/metrics/cpu.usage")).StatusCode);
    }

    [Theory]
    [InlineData("bogus", "")]
    [InlineData("cpu.usage", "maxPoints=0")]
    [InlineData("cpu.usage", "maxPoints=5000")]
    [InlineData("cpu.usage", "from=2026-01-02T00:00:00Z&to=2026-01-01T00:00:00Z")]
    [InlineData("cpu.usage", "from=2026-01-01T00:00:00Z&to=2026-01-01T00:00:00Z")]
    [InlineData("cpu.usage", "from=2026-01-01T00:00:00Z&to=2026-03-01T00:00:00Z")]
    public async Task Series_InvalidParameters_Return400(string kind, string query)
    {
        var host = await backend.CreateHostAsync();

        var response = await backend.Client.GetAsync($"/api/hosts/{host}/metrics/{kind}?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}

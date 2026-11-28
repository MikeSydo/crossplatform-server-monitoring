using Monitoring.Backend.Data.Entities;
using Monitoring.Shared.Contracts;
using Npgsql;

namespace Monitoring.Backend.Metrics;

/// <summary>Read side of stored metrics: latest values and bucketed series for charts.</summary>
public sealed class MetricQueryService(NpgsqlDataSource dataSource)
{
    public const int DefaultMaxPoints = 500;
    public const int MaxMaxPoints = 2000;
    public static readonly TimeSpan MaxRange = TimeSpan.FromDays(31);

    // T_max (60 s) plus a 30 s flush: a longer silence between buckets is shown as a break.
    private static readonly TimeSpan GapTolerance = TimeSpan.FromSeconds(90);

    private static readonly HashSet<string> KnownKinds = ["cpu.usage", "mem.used", "disk.used", "net.rx", "net.tx"];

    public static bool IsKnownKind(string kind) => KnownKinds.Contains(kind);

    /// <summary>Bucket width in whole seconds. Half of maxPoints is used so that inserted breaks cannot exceed the limit.</summary>
    public static int BucketSeconds(DateTimeOffset from, DateTimeOffset to, int maxPoints)
    {
        var buckets = Math.Max(1, maxPoints / 2);
        return Math.Max(1, (int)Math.Ceiling((to - from).TotalSeconds / buckets));
    }

    /// <summary>Latest sample of each series of the host, or null if the host does not exist or is archived.</summary>
    public async Task<IReadOnlyList<LatestMetric>?> GetLatestAsync(Guid hostId, CancellationToken ct)
    {
        if (!await HostExistsAsync(hostId, ct))
        {
            return null;
        }

        var result = new List<LatestMetric>();
        await using var command = dataSource.CreateCommand(
            "SELECT k.code, k.unit, s.instance, m.ts, m.value " +
            "FROM telemetry.metric_series s " +
            "JOIN telemetry.metric_kind k ON k.id = s.metric_kind_id " +
            "CROSS JOIN LATERAL (SELECT ts, value FROM telemetry.metric_sample WHERE series_id = s.id ORDER BY ts DESC LIMIT 1) m " +
            "WHERE s.host_id = @host ORDER BY k.id, s.instance");
        command.Parameters.AddWithValue("host", hostId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            result.Add(new LatestMetric(
                reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.GetFieldValue<DateTimeOffset>(3), reader.GetDouble(4)));
        }

        return result;
    }

    /// <summary>Bucketed series, or null if the host or the series does not exist.</summary>
    public async Task<MetricSeriesResponse?> GetSeriesAsync(
        Guid hostId, string kind, string instance, DateTimeOffset from, DateTimeOffset to, int maxPoints, CancellationToken ct)
    {
        if (!await HostExistsAsync(hostId, ct))
        {
            return null;
        }

        int seriesId;
        string unit;
        await using (var lookup = dataSource.CreateCommand(
            "SELECT s.id, k.unit FROM telemetry.metric_series s " +
            "JOIN telemetry.metric_kind k ON k.id = s.metric_kind_id " +
            "WHERE s.host_id = @host AND k.code = @kind AND s.instance = @instance"))
        {
            lookup.Parameters.AddWithValue("host", hostId);
            lookup.Parameters.AddWithValue("kind", kind);
            lookup.Parameters.AddWithValue("instance", instance);
            await using var reader = await lookup.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                return null;
            }

            seriesId = reader.GetInt32(0);
            unit = reader.GetString(1);
        }

        var width = BucketSeconds(from, to, maxPoints);
        var buckets = new List<(DateTimeOffset Ts, double Value)>();
        await using (var command = dataSource.CreateCommand(
            "SELECT time_bucket(make_interval(secs => @width), ts) AS bucket, avg(value) " +
            "FROM telemetry.metric_sample WHERE series_id = @series AND ts >= @from AND ts < @to " +
            "GROUP BY bucket ORDER BY bucket"))
        {
            command.Parameters.AddWithValue("width", (double)width);
            command.Parameters.AddWithValue("series", seriesId);
            command.Parameters.AddWithValue("from", from);
            command.Parameters.AddWithValue("to", to);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                buckets.Add((reader.GetFieldValue<DateTimeOffset>(0), reader.GetDouble(1)));
            }
        }

        var points = WithBreaks(buckets, TimeSpan.FromSeconds(width));
        if (points.Count > maxPoints)
        {
            points = points.GetRange(points.Count - maxPoints, maxPoints);
        }

        return new MetricSeriesResponse(kind, unit, instance, width, points);
    }

    private static List<MetricPointDto> WithBreaks(List<(DateTimeOffset Ts, double Value)> buckets, TimeSpan width)
    {
        var points = new List<MetricPointDto>(buckets.Count);
        for (var i = 0; i < buckets.Count; i++)
        {
            if (i > 0 && buckets[i].Ts - buckets[i - 1].Ts > width + GapTolerance)
            {
                points.Add(new MetricPointDto(buckets[i - 1].Ts + width, null));
            }

            points.Add(new MetricPointDto(buckets[i].Ts, buckets[i].Value));
        }

        return points;
    }

    private async Task<bool> HostExistsAsync(Guid hostId, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("SELECT 1 FROM app.host WHERE id = @id AND status <> @archived");
        command.Parameters.AddWithValue("id", hostId);
        command.Parameters.AddWithValue("archived", HostStatus.Archived);
        return await command.ExecuteScalarAsync(ct) is not null;
    }
}

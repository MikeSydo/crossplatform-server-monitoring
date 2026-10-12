using Monitoring.Shared.Metrics;
using Npgsql;
using NpgsqlTypes;

namespace Monitoring.Backend.Ingest;

/// <summary>Bulk-inserts samples with binary COPY inside the caller's transaction.</summary>
public sealed class SampleWriter
{
    public async Task WriteAsync(
        NpgsqlConnection connection,
        int seriesId,
        MetricPoint[] points,
        short kind,
        CancellationToken cancellationToken)
    {
        await using var importer = await connection.BeginBinaryImportAsync(
            "COPY telemetry.metric_sample (series_id, ts, value, kind) FROM STDIN (FORMAT BINARY)",
            cancellationToken);

        foreach (var point in points)
        {
            await importer.StartRowAsync(cancellationToken);
            await importer.WriteAsync(seriesId, NpgsqlDbType.Integer, cancellationToken);
            await importer.WriteAsync(DateTimeOffset.FromUnixTimeSeconds(point.Timestamp), NpgsqlDbType.TimestampTz, cancellationToken);
            await importer.WriteAsync(point.Value, NpgsqlDbType.Double, cancellationToken);
            await importer.WriteAsync(kind, NpgsqlDbType.Smallint, cancellationToken);
        }

        await importer.CompleteAsync(cancellationToken);
    }
}

using Monitoring.Shared.Metrics;
using Monitoring.Shared.Reconstruction;
using Npgsql;
using NpgsqlTypes;

namespace Monitoring.Backend.Ingest;

/// <summary>Bulk-inserts samples with binary COPY inside the caller's transaction.</summary>
public sealed class SampleWriter
{
    private const string CopyCommand =
        "COPY telemetry.metric_sample (series_id, ts, value, kind) FROM STDIN (FORMAT BINARY)";

    public static async Task WriteAsync(
        NpgsqlConnection connection,
        int seriesId,
        MetricPoint[] points,
        short kind,
        CancellationToken cancellationToken)
    {
        await using var importer = await connection.BeginBinaryImportAsync(CopyCommand, cancellationToken);

        foreach (var point in points)
        {
            await WriteRowAsync(importer, seriesId, point.Timestamp, point.Value, kind, cancellationToken);
        }

        await importer.CompleteAsync(cancellationToken);
    }

    /// <summary>Writes a reconstructed signal: transmitted knots as kind 1, the points derived between them as kind 0.</summary>
    public async Task WriteAsync(
        NpgsqlConnection connection,
        int seriesId,
        List<ReconstructedSample> samples,
        CancellationToken cancellationToken)
    {
        await using var importer = await connection.BeginBinaryImportAsync(CopyCommand, cancellationToken);

        foreach (var sample in samples)
        {
            var kind = sample.IsKnot ? SampleKind.Knot : SampleKind.Interpolated;
            await WriteRowAsync(importer, seriesId, sample.Timestamp, sample.Value, kind, cancellationToken);
        }

        await importer.CompleteAsync(cancellationToken);
    }

    private static async Task WriteRowAsync(
        NpgsqlBinaryImporter importer, int seriesId, long timestamp, double value, short kind, CancellationToken cancellationToken)
    {
        await importer.StartRowAsync(cancellationToken);
        await importer.WriteAsync(seriesId, NpgsqlDbType.Integer, cancellationToken);
        await importer.WriteAsync(DateTimeOffset.FromUnixTimeSeconds(timestamp), NpgsqlDbType.TimestampTz, cancellationToken);
        await importer.WriteAsync(value, NpgsqlDbType.Double, cancellationToken);
        await importer.WriteAsync(kind, NpgsqlDbType.Smallint, cancellationToken);
    }
}

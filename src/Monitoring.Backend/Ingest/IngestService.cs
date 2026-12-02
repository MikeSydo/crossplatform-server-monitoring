using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;
using Monitoring.Shared.Reconstruction;
using Npgsql;

namespace Monitoring.Backend.Ingest;

/// <summary>
/// Stores a validated batch in one transaction. The ingest_batch row goes in first, so a repeated
/// batch ID writes nothing else (ARCHITECTURE.md section 4.3).
/// </summary>
public sealed class IngestService(NpgsqlDataSource dataSource, SampleWriter sampleWriter, TimeProvider clock)
{
    /// <summary>
    /// Agents that send at the same moment can deadlock in PostgreSQL, for example when their first batches
    /// create the same new TimescaleDB chunk. The whole transaction rolls back, so it is simply run again.
    /// </summary>
    public Task<IngestResult> IngestAsync(ParsedBatch batch, CancellationToken cancellationToken) =>
        TransientDatabaseRetry.RunAsync(token => IngestOnceAsync(batch, token), TransientDatabaseRetry.DefaultDelay, cancellationToken);

    private async Task<IngestResult> IngestOnceAsync(ParsedBatch batch, CancellationToken cancellationToken)
    {
        var header = batch.Header;
        var now = clock.GetUtcNow();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        if (!await HostExistsAsync(connection, header.HostId, cancellationToken))
        {
            return new IngestResult(IngestOutcome.UnknownHost);
        }

        var batchId = await InsertBatchAsync(connection, batch, now, cancellationToken);
        if (batchId is null)
        {
            return new IngestResult(IngestOutcome.Duplicate);
        }

        List<ReconstructedSample>? reconstructed = null;
        foreach (var series in batch.Series)
        {
            var (seriesId, lastKnot) = await UpsertSeriesAsync(connection, header.HostId, series, now, cancellationToken);
            if (lastKnot is { } last && series.Points[0].Timestamp <= last.Timestamp)
            {
                return new IngestResult(
                    IngestOutcome.Rejected,
                    new ValidationFailure("non_monotonic_batch", "The batch starts at or before the last stored point of a series."));
            }

            if (header.Algorithm == AlgorithmId.Raw)
            {
                await SampleWriter.WriteAsync(connection, seriesId, series.Points, SampleKind.Knot, cancellationToken);
            }
            else
            {
                // The stored last knot joins this stream to the previous batch (ARCHITECTURE.md section 4.3).
                reconstructed ??= [];
                reconstructed.Clear();
                var error = SignalReconstructor.TryExpand(header.Algorithm, lastKnot, series.Points, reconstructed);
                if (error != ReconstructionError.None)
                {
                    return new IngestResult(IngestOutcome.Rejected, FromReconstruction(error));
                }

                await sampleWriter.WriteAsync(connection, seriesId, reconstructed, cancellationToken);
            }

            await InsertBatchSeriesAsync(connection, seriesId, batchId.Value, series, cancellationToken);
            await UpdateLastKnotAsync(connection, seriesId, series.Points[^1], cancellationToken);
        }

        await TouchHostAsync(connection, header.HostId, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new IngestResult(IngestOutcome.Created);
    }

    private static async Task<bool> HostExistsAsync(NpgsqlConnection connection, Guid hostId, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            "SELECT 1 FROM app.host WHERE id = @host_id AND status <> 'Archived'", connection);
        command.Parameters.AddWithValue("host_id", hostId);
        return await command.ExecuteScalarAsync(ct) is not null;
    }

    private static async Task<long?> InsertBatchAsync(
        NpgsqlConnection connection, ParsedBatch batch, DateTimeOffset now, CancellationToken ct)
    {
        var timestamps = batch.Series.SelectMany(s => s.Points).Select(p => p.Timestamp).ToArray();
        object firstTs = timestamps.Length == 0 ? DBNull.Value : DateTimeOffset.FromUnixTimeSeconds(timestamps.Min());
        object lastTs = timestamps.Length == 0 ? DBNull.Value : DateTimeOffset.FromUnixTimeSeconds(timestamps.Max());

        await using var command = new NpgsqlCommand(
            """
            INSERT INTO telemetry.ingest_batch
                (host_id, batch_uid, protocol_version, algorithm_id, payload_bytes, first_ts, last_ts, received_at)
            VALUES
                (@host_id, @batch_uid, @protocol_version, @algorithm_id, @payload_bytes, @first_ts, @last_ts, @received_at)
            ON CONFLICT (host_id, batch_uid) DO NOTHING
            RETURNING id
            """,
            connection);
        command.Parameters.AddWithValue("host_id", batch.Header.HostId);
        command.Parameters.AddWithValue("batch_uid", batch.Header.BatchId);
        command.Parameters.AddWithValue("protocol_version", (short)ProtocolConstants.Version);
        command.Parameters.AddWithValue("algorithm_id", (short)batch.Header.Algorithm);
        command.Parameters.AddWithValue("payload_bytes", batch.PayloadBytes);
        command.Parameters.AddWithValue("first_ts", firstTs);
        command.Parameters.AddWithValue("last_ts", lastTs);
        command.Parameters.AddWithValue("received_at", now);
        return await command.ExecuteScalarAsync(ct) as long?;
    }

    // The no-op DO UPDATE returns the existing row and keeps it locked, which serializes concurrent batches of one series.
    private static async Task<(int SeriesId, MetricPoint? LastKnot)> UpsertSeriesAsync(
        NpgsqlConnection connection, Guid hostId, ParsedSeries series, DateTimeOffset now, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO telemetry.metric_series (host_id, metric_kind_id, instance, created_at)
            VALUES (@host_id, @metric_kind_id, '', @created_at)
            ON CONFLICT (host_id, metric_kind_id, instance) DO UPDATE SET instance = EXCLUDED.instance
            RETURNING id, last_knot_ts, last_knot_value
            """,
            connection);
        command.Parameters.AddWithValue("host_id", hostId);
        command.Parameters.AddWithValue("metric_kind_id", (short)series.Kind);
        command.Parameters.AddWithValue("created_at", now);

        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        MetricPoint? lastKnot = reader.IsDBNull(1) || reader.IsDBNull(2)
            ? null
            : new MetricPoint(reader.GetFieldValue<DateTimeOffset>(1).ToUnixTimeSeconds(), reader.GetDouble(2));
        return (reader.GetInt32(0), lastKnot);
    }

    private static ValidationFailure FromReconstruction(ReconstructionError error) => error switch
    {
        ReconstructionError.NonMonotonicTimestamps =>
            new ValidationFailure("non_monotonic_timestamps", "Knot timestamps within a series must increase, except for a run-start marker."),
        ReconstructionError.InvalidRunMarker =>
            new ValidationFailure("invalid_run_marker", "A repeated knot timestamp must repeat the knot value."),
        _ => new ValidationFailure("unsupported_algorithm", "The algorithm has no reconstruction."),
    };

    private static async Task InsertBatchSeriesAsync(
        NpgsqlConnection connection, int seriesId, long batchId, ParsedSeries series, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO telemetry.batch_series
                (series_id, batch_id, epsilon, raw_point_count, knot_count, anchor_count, encoded_bytes)
            VALUES
                (@series_id, @batch_id, @epsilon, @raw_point_count, @knot_count, @anchor_count, @encoded_bytes)
            """,
            connection);
        command.Parameters.AddWithValue("series_id", seriesId);
        command.Parameters.AddWithValue("batch_id", batchId);
        command.Parameters.AddWithValue("epsilon", series.Epsilon);
        command.Parameters.AddWithValue("raw_point_count", series.RawCount);
        command.Parameters.AddWithValue("knot_count", series.KnotCount);
        command.Parameters.AddWithValue("anchor_count", series.AnchorCount);
        command.Parameters.AddWithValue("encoded_bytes", series.EncodedBytes);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task UpdateLastKnotAsync(
        NpgsqlConnection connection, int seriesId, MetricPoint last, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE telemetry.metric_series SET last_knot_ts = @ts, last_knot_value = @value WHERE id = @id", connection);
        command.Parameters.AddWithValue("ts", DateTimeOffset.FromUnixTimeSeconds(last.Timestamp));
        command.Parameters.AddWithValue("value", last.Value);
        command.Parameters.AddWithValue("id", seriesId);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task TouchHostAsync(NpgsqlConnection connection, Guid hostId, DateTimeOffset now, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE app.host SET last_seen_at = @now WHERE id = @host_id", connection);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("host_id", hostId);
        await command.ExecuteNonQueryAsync(ct);
    }
}

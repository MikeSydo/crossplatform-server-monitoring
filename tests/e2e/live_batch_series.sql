-- Per-batch series counters of one host, for the live traffic analysis (decision A41).
-- psql variable: host (display name). Run with psql --csv -v host=NAME -f live_batch_series.sql
SELECT b.batch_uid,
       m.metric_kind_id AS metric,
       bs.epsilon,
       bs.raw_point_count,
       bs.knot_count,
       bs.anchor_count,
       bs.encoded_bytes
FROM telemetry.batch_series bs
JOIN telemetry.ingest_batch b ON b.id = bs.batch_id
JOIN telemetry.metric_series m ON m.id = bs.series_id
JOIN app.host h ON h.id = b.host_id
WHERE h.display_name = :'host'
ORDER BY b.id, m.metric_kind_id;

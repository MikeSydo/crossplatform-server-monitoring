-- Every batch one host sent, for the live traffic analysis (decision A41).
-- payload_bytes is the HTTP body length (B_wire); a batch without series is an idle heartbeat.
-- psql variable: host (display name). Run with psql --csv -v host=NAME -f live_batches.sql
SELECT b.batch_uid,
       b.algorithm_id,
       b.payload_bytes,
       extract(epoch FROM b.first_ts)::bigint AS first_ts,
       extract(epoch FROM b.last_ts)::bigint AS last_ts,
       extract(epoch FROM b.received_at)::bigint AS received_at,
       (SELECT count(*) FROM telemetry.batch_series bs WHERE bs.batch_id = b.id) AS series_count
FROM telemetry.ingest_batch b
JOIN app.host h ON h.id = b.host_id
WHERE h.display_name = :'host'
ORDER BY b.id;

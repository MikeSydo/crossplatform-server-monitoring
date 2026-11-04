-- X of the whole HTTP body per run, from telemetry.ingest_batch.payload_bytes.
--
-- payload_bytes is the body length: header, sections, and streams. HTTP headers and TLS are excluded.
-- Heartbeat batches (no batch_series rows, 37 bytes) are counted separately and left out of X.
-- Parameter :sweep_prefix selects one sweep, for example 'sweep-20261016T120000-'.

WITH sweep_host AS (
    SELECT h.id AS host_id,
           regexp_replace(h.display_name, '-(raw|swing|deadband|gorilla)$', '') AS run_name,
           substring(h.display_name FROM '-(raw|swing|deadband|gorilla)$') AS role
    FROM app.host h
    WHERE starts_with(h.display_name, :sweep_prefix)
),
batch AS (
    SELECT h.run_name,
           h.role,
           b.payload_bytes,
           EXISTS (SELECT 1 FROM telemetry.batch_series bs WHERE bs.batch_id = b.id) AS has_series
    FROM sweep_host h
    JOIN telemetry.ingest_batch b ON b.host_id = h.host_id
),
per_host AS (
    SELECT run_name,
           role,
           count(*) FILTER (WHERE has_series) AS batches,
           coalesce(sum(payload_bytes) FILTER (WHERE has_series), 0) AS payload_bytes,
           count(*) FILTER (WHERE NOT has_series) AS heartbeat_batches,
           coalesce(sum(payload_bytes) FILTER (WHERE NOT has_series), 0) AS heartbeat_bytes
    FROM batch
    GROUP BY run_name, role
)
SELECT o.run_name,
       o.role AS filter,
       o.batches,
       o.payload_bytes,
       o.heartbeat_batches,
       o.heartbeat_bytes,
       r.batches AS raw_batches,
       r.payload_bytes AS raw_payload_bytes,
       (1 - o.payload_bytes::float8 / r.payload_bytes) * 100 AS x_full_body_percent
FROM per_host o
JOIN per_host r ON r.run_name = o.run_name AND r.role = 'raw'
WHERE o.role <> 'raw'
ORDER BY o.run_name;

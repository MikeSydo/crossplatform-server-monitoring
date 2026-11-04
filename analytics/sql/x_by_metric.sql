-- X per run and metric kind, from telemetry.batch_series alone.
--
-- One mock-feed run creates two hosts: <run>-raw (baseline level 2 on the raw endpoint) and
-- <run>-<filter> (the optimized endpoint). Each optimized series is compared with the raw series of
-- the same run, so both sides carry the same samples.
--
--   x_streams_percent    streams only: encoded_bytes against 16 bytes per raw point (codec efficiency)
--   x_sections_percent   streams plus the 13-byte series sections, batch header excluded
--   x_full_body_percent  the metric's share of the HTTP body: streams, sections, and the 37-byte
--                        header split evenly over the sections of its batch. The shares of a host add
--                        up to its payload_bytes (heartbeat batches have no sections and are excluded).
--
-- Parameter :sweep_prefix selects one sweep, for example 'sweep-20261016T120000-'.

WITH sweep_host AS (
    SELECT h.id AS host_id,
           regexp_replace(h.display_name, '-(raw|swing|deadband|gorilla)$', '') AS run_name,
           substring(h.display_name FROM '-(raw|swing|deadband|gorilla)$') AS role
    FROM app.host h
    WHERE starts_with(h.display_name, :sweep_prefix)
),
batch_sections AS (
    SELECT bs.batch_id, count(*) AS sections
    FROM telemetry.batch_series bs
    JOIN telemetry.ingest_batch b ON b.id = bs.batch_id
    JOIN sweep_host h ON h.host_id = b.host_id
    GROUP BY bs.batch_id
),
per_series AS (
    SELECT h.run_name,
           h.role,
           k.code AS metric,
           max(bs.epsilon) AS epsilon,
           sum(bs.raw_point_count) AS raw_points,
           sum(bs.knot_count) AS knots,
           sum(bs.anchor_count) AS anchors,
           count(*) AS sections,
           sum(bs.encoded_bytes) AS stream_bytes,
           sum(bs.encoded_bytes + 13) AS section_bytes,
           sum(bs.encoded_bytes + 13 + 37.0 / n.sections) AS body_share_bytes
    FROM sweep_host h
    JOIN telemetry.ingest_batch b ON b.host_id = h.host_id
    JOIN telemetry.batch_series bs ON bs.batch_id = b.id
    JOIN batch_sections n ON n.batch_id = bs.batch_id
    JOIN telemetry.metric_series s ON s.id = bs.series_id
    JOIN telemetry.metric_kind k ON k.id = s.metric_kind_id
    GROUP BY h.run_name, h.role, k.code
)
SELECT o.run_name,
       o.role AS filter,
       o.metric,
       o.epsilon,
       o.raw_points,
       o.knots,
       o.anchors,
       o.sections,
       o.stream_bytes,
       o.section_bytes,
       o.body_share_bytes,
       r.raw_points AS baseline_raw_points,
       r.stream_bytes AS baseline_stream_bytes,
       r.section_bytes AS baseline_section_bytes,
       r.body_share_bytes AS baseline_body_share_bytes,
       16 * r.raw_points AS level2_bytes,
       (1 - o.stream_bytes::float8 / (16 * r.raw_points)) * 100 AS x_streams_percent,
       (1 - o.section_bytes::float8 / r.section_bytes) * 100 AS x_sections_percent,
       (1 - o.body_share_bytes::float8 / r.body_share_bytes) * 100 AS x_full_body_percent
FROM per_series o
JOIN per_series r ON r.run_name = o.run_name AND r.metric = o.metric AND r.role = 'raw'
WHERE o.role <> 'raw'
ORDER BY o.run_name, o.metric;

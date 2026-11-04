-- Epsilon and counters per metric kind for one host, for compare_agent_trace.py.
-- psql variable: host (display name). Run with psql --csv -v host=NAME -f agent_epsilons.sql
SELECT m.metric_kind_id AS metric,
       max(b.epsilon) AS epsilon,
       count(*) AS sections,
       sum(b.raw_point_count) AS raw_points,
       sum(b.knot_count) AS knots,
       sum(b.anchor_count) AS anchors,
       sum(b.encoded_bytes) AS stream_bytes
FROM telemetry.batch_series b
JOIN telemetry.metric_series m ON m.id = b.series_id
JOIN app.host h ON h.id = m.host_id
WHERE h.display_name = :'host'
GROUP BY 1
ORDER BY 1;

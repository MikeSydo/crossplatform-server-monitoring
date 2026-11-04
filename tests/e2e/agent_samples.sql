-- Samples the backend stored for one host, for compare_agent_trace.py.
-- psql variable: host (display name). Run with psql --csv -v host=NAME -f agent_samples.sql
SELECT m.metric_kind_id AS metric, extract(epoch FROM s.ts)::bigint AS timestamp, s.value, s.kind
FROM telemetry.metric_sample s
JOIN telemetry.metric_series m ON m.id = s.series_id
JOIN app.host h ON h.id = m.host_id
WHERE h.display_name = :'host'
ORDER BY 1, 2;

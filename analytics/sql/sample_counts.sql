-- Stored samples per host and metric: transmitted knots (kind 1) and reconstructed points (kind 0).
-- A run-start marker is two knots in the stream but one stored sample, so knots in batch_series
-- minus knot_samples counts the markers.
-- Parameter :sweep_prefix selects one sweep, for example 'sweep-20261016T120000-'.

SELECT regexp_replace(h.display_name, '-(raw|swing|deadband|gorilla)$', '') AS run_name,
       substring(h.display_name FROM '-(raw|swing|deadband|gorilla)$') AS role,
       k.code AS metric,
       count(*) AS samples,
       count(*) FILTER (WHERE m.kind = 1) AS knot_samples,
       count(*) FILTER (WHERE m.kind = 0) AS interpolated_samples
FROM app.host h
JOIN telemetry.metric_series s ON s.host_id = h.id
JOIN telemetry.metric_kind k ON k.id = s.metric_kind_id
JOIN telemetry.metric_sample m ON m.series_id = s.id
WHERE starts_with(h.display_name, :sweep_prefix)
GROUP BY h.display_name, k.code
ORDER BY h.display_name, k.code;

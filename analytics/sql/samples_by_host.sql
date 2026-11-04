-- The stored 1 Hz signal of one host, as the backend reconstructed it with SignalReconstructor.
-- Parameter :host_name is the display name, for example 'sweep-20261016T120000-swing-p1-f30-s42-swing'.

SELECT k.code AS metric,
       extract(epoch FROM m.ts)::bigint AS timestamp,
       m.value,
       m.kind
FROM app.host h
JOIN telemetry.metric_series s ON s.host_id = h.id
JOIN telemetry.metric_kind k ON k.id = s.metric_kind_id
JOIN telemetry.metric_sample m ON m.series_id = s.id
WHERE h.display_name = :host_name
ORDER BY k.code, m.ts;

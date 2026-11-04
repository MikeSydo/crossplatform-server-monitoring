# Primary analysis (task 1.14)

Research calculations outside the application (`COURSEWORK_CONTEXT.md` B5). Definitions of X and Y are in
`COURSEWORK_CONTEXT.md` B2. Results go to the Results log in `GOAL.md`.

| File | Purpose |
|---|---|
| `run_sweep.py` | Calls `Monitoring.Agent mock-feed` once per configuration (seeds, flush intervals, filters, epsilon levels) and writes the manifest `results/runs.csv` |
| `sql/x_by_metric.sql` | X per run and metric kind from `telemetry.batch_series`: streams only, with sections, and the metric's share of the full body |
| `sql/x_full_body_by_run.sql` | X of the whole body from `telemetry.ingest_batch.payload_bytes`, heartbeat batches separate |
| `sql/sample_counts.sql`, `sql/samples_by_host.sql` | Stored samples for Y and for the run-start marker count |
| `metrics.py` | Y_max, Y_norm, MAE, RMSE, the reconstruction rule check, and every table |
| `report.py` | Loads one sweep and writes `results/tables/*.csv`, `results/tables/results_log.md`, `results/plots/*.png` |

Only `results/` is generated and gitignored. The SQL takes the parameter `:sweep_prefix`
(for example `sweep-20261016T120000-`) and also runs in DataGrip.

## Run

1. Start the database (`docker compose -f docker-compose.yml -f docker-compose.dev.yml up -d db`) and the backend
   in Development on `http://localhost:5103` with `Enrollment__RateLimitPerMinute=1000` in its environment (every run
   enrolls two hosts, the default limit is 10 per minute). A clean database is not required: a sweep is selected by its ID.
2. `pip install -r analytics/requirements.txt`
3. `python analytics/run_sweep.py` (99 runs by default, `--dry-run` lists them).
4. Set `ANALYTICS_DB_URL` (for example `postgresql+psycopg2://USER:PASSWORD@127.0.0.1:5432/monitoring`) and run
   `python analytics/report.py`. It analyses the most recent sweep of the manifest.
5. Tests: `python -m unittest discover -s analytics/tests`

## Measurement notes

- Each mock-feed run creates its own pair of hosts, `<run>-raw` on the raw endpoint (level 2) and `<run>-<filter>`
  on the optimized endpoint, so X compares two real bodies with identical framing (decision A11).
- Y compares the samples the backend stored (reconstructed by `SignalReconstructor`) with the exported original
  trace. `rule_deviation` recomputes every stored reconstructed point from the stored knots with the same rule
  (linear for Swing and pass-through, step-hold for Deadband) and must be 0.
- Epsilon is a percent of the value range of each seed's trace, rounded to float32. One `--epsilon-net` covers
  both network directions and uses the smaller of the two ranges.

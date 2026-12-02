# Analysis

Research calculations outside the application. The measured results, with the definitions of X and Y, are in
`Result_Log.md`.

| Part | What it measures | Needs |
|---|---|---|
| Traffic analysis: dataset | 30-day mock traces per load profile, replayed offline through every level | .NET SDK and Python only |
| Traffic analysis: live | About 24 hours of real agents on GitHub-hosted Linux and Windows runners | GitHub Actions |
| Mock sweep through the backend | The first analysis: one-hour mock traces fed through the real ingest endpoints | Database and backend |

Only `results/` is generated and gitignored. Run every command from the repository root.

# Traffic analysis: dataset and live run

This part answers the research question with two independent sources. Each one has idle and load profiles,
and each is reported per metric with X next to Y:

- **Dataset**: a deterministic 30-day trace at 1 Hz per load profile, replayed offline through every level.
  Results are bytes per host and day; a longer period is that number multiplied.
- **Live**: about 24 hours on fresh GitHub-hosted Linux and Windows runners. On each runner a raw agent
  (level 2) and a swing agent (level 4) run side by side on the same host, so both see the same signal.

Only the agent's traffic is compared, as HTTP body bytes with headers and TLS excluded. Storage size is out
of scope because the backend stores the reconstructed 1 Hz series for every algorithm.

| File | Purpose |
|---|---|
| `replay_sweep.py` | Generates the 30-day traces into `datasets/mock-<profile>-seed<seed>/` with `manifest.json`, then runs `Monitoring.Agent replay` over the grid. Writes `results/traffic/<sweep>/replay-*.csv` |
| `dataset_report.py` | Turns a replay sweep into tables, plots, and rows for `Result_Log.md`. With `--db-sweep` it checks the replay against what the backend stored for the same trace |
| `live_report.py` | Turns the artifacts of `.github/workflows/live.yml` into the measured and replayed tables, and copies the live traces for `datasets/live/` |
| `traffic.py`, `traffic_plots.py` | Pure calculations and figures shared by both reports |
| `datasets/` | Dataset and live traces. See `datasets/README.md` for what is committed |
| `../tests/e2e/load_profile.py` | Idle and load activities on a live runner: CPU, memory, disk, and rate-limited HTTP downloads from the Microsoft CDN |
| `../tests/e2e/live_segment.sh`, `live_segment.ps1` | One live segment on a Linux or Windows runner |

The levels of comparison are below. The figures label level 4 as `gorilla + swing` and
`gorilla + deadband`, because a lossy filter is always followed by Gorilla.

| Level | Format |
|---|---|
| 1 | JSON, estimated from the trace (nothing is sent as JSON) |
| 2 | Raw binary, 16 bytes per point in the same envelope |
| 3 | Gorilla only, Y = 0 |
| 4 | Swing or Deadband plus Gorilla, Y_max <= epsilon |

X is `(1 - bytes / level 2 bytes) * 100`. It is reported in three forms:
- `x_streams`: Gorilla streams only (codec efficiency);
- `x_full_body`: the metric's share of the HTTP body, with each batch header split over its sections;
- per configuration: the whole body.

Y_max, Y_norm, MAE, and RMSE compare the reconstruction made by `SignalReconstructor`, the backend's own
implementation, with the original trace point for point. A stored point without a trace sample is:
- `filled` when it lies inside a missed tick (two samples 2 s apart). The backend reconstructs that second by
  design, and there is no sample to compare it with;
- `extra` anywhere else, which is an error.

`violations.csv` must be empty: no bound violation, no missing and no extra point.

## Run guide: dataset

No backend, database, or Docker is needed for steps 1 to 4: the replay runs the agent's pipeline and the
backend's reconstruction inside one process.

1. Install the analysis packages (once):

   ```
   pip install -r analytics/requirements.txt
   ```

2. Generate the three 30-day traces (idle, load, mixed) and replay them through the grid: raw, Gorilla, Swing,
   and Deadband, with epsilon at 0.1, 0.5, 1, 2, and 5 % of the range and flush intervals of 10, 20, and 30 s.

   ```
   python analytics/replay_sweep.py --sweep-id dataset
   ```

   - The traces take about 0.9 GB in `analytics/datasets/`: about 300 MB and 12.9 million points per profile.
   - A trace that already exists and matches its `manifest.json` is reused, so a rerun only replays.
   - On the development machine the whole sweep took about 2 minutes.

3. Build the report:

   ```
   python analytics/dataset_report.py --sweep-id dataset
   ```

   The output goes to `analytics/results/traffic/dataset/report/`:
   - `levels.csv` and `levels.png`: bytes per host and day for levels 1 to 4, with X against level 2;
   - `metrics.csv`: X and Y per metric at the reference configuration (flush 30 s, epsilon 1 % of the range);
   - `tradeoff.csv` and `tradeoff-<profile>.png`: X and Y for every epsilon;
   - `flush.csv` and `flush.png`: X for every flush interval;
   - `fleet.csv`: the levels for a fleet of 1000 hosts (`--hosts`);
   - `violations.csv`: must be empty. The script exits with 1 otherwise;
   - `results_log.md`: rows for `Result_Log.md`.

4. Copy the rows of `results_log.md` into the dataset table of `Result_Log.md`.

5. Optional: check that the backend stores exactly what the replay counts. This feeds a whole trace through
   the real ingest endpoints; each run sends the trace to two new hosts, `-raw` and `-swing`. One simulated day
   of the load profile has already matched byte for byte.
   1. Start a test stack with its own database, either `docker-compose.test.yml` (see its header) or the
      backend in Development with `Enrollment__RateLimitPerMinute=1000`.
   2. Set `ANALYTICS_DB_URL`.
   3. Feed the trace and run the check:

      ```
      python analytics/run_sweep.py --profile load --duration 2592000 --seeds 42 --flush 30 --percents 1 --filters swing --traces-dir analytics/datasets/mock-load-seed42 --sweep-id dbload30d
      ```

      ```
      python analytics/dataset_report.py --sweep-id dataset --db-sweep dbload30d
      ```

   - **Expected result:** `db_check.csv` reports every run identical, for both the raw and the optimized body
     bytes and the knot counts.
   - **Run time:** about 106 s per simulated day on the development machine, so about 55 minutes per profile and
     filter for a 30-day trace.
   - **Disk:** about 26 million samples per run (two hosts).
   - **Avoid** `report.py` on a 30-day sweep: it loads every stored sample into memory.

6. Commit the `manifest.json` files. The 30-day traces are gitignored; publish them separately (see
   `datasets/README.md`).

## Run guide: live (about 24 h on real runners)

The workflow, the segment scripts, and the report are described in `.github/workflows/live.yml`. A GitHub-hosted
job lasts at most 6 hours, so the day is a chain of segments: each one is a job on a fresh runner with the
database, the backend, the two agents (on Windows as services, so they stop gracefully), and the load generator.

1. **Smoke run** (about 25 minutes). It checks the chain end to end with 2 segments of 10 minutes per OS (idle,
   then load). Create the label once, then add it to a pull request with the change:

   ```
   gh label create live-smoke --description "Short live traffic run (2 x 10 min per OS)"
   ```

   ```
   gh pr edit <pull request number> --add-label live-smoke
   ```

   Check that every job is green and that the `live-report` artifact holds `measured.csv` and `levels.png`.
   The network peak under load in `live-<os>-seg2/swing-trace.csv` (metrics 4 and 5) sets the network epsilon
   of the full run: 1 % of that peak. The smoke runs measured a peak of about 11 MB/s, so 110000 B/s.

2. **Full run.** GitHub dispatches only workflows that exist on the default branch, so merge to `main` first.
   Then start the run:

   ```
   gh workflow run live.yml --ref main -f eps_net=110000
   ```

   Or start it from the Actions tab: live, then Run workflow. Defaults:
   - five segments of 290 minutes: idle, load, idle, load, idle;
   - epsilon 1 percentage point for cpu, mem, and disk;
   - network load from rate-limited downloads of the .NET SDK on the Microsoft CDN (speed-test services refuse
     GitHub runners; nothing is uploaded).

   Linux and Windows run in parallel, so the whole run takes about 25 hours. Follow it with
   `gh run list --workflow live.yml --limit 1` and `gh run watch`.

3. **Get the report:**

   ```
   gh run download <run id> -n live-report -D analytics/results/traffic/live
   ```

   Or download every segment and rebuild the report locally after `dotnet build src/Monitoring.Agent`:

   ```
   gh run download <run id> -p "live-*-seg*" -D live-artifacts
   ```

   ```
   python analytics/live_report.py --artifacts live-artifacts --out analytics/results/traffic/live
   ```

   The report holds:
   - `measured.csv`: bytes per day of the raw and the swing agent, and X between them;
   - `measured_y.csv`: Y of the stored samples against the agent's trace, with the missing, extra, and filled counts;
   - the same replay tables and figures as the dataset report. The reference is epsilon at 1 % of each
     series' range, as in the dataset, so both sources report X at the same error bound (`--setting abs`
     switches to the agents' own epsilons). The measured X between the two agents confirms it on real traffic.

   `violations.csv` must be empty, and `measured_y.csv` must have no missing and no extra points.
   GitHub keeps the artifacts for 90 days, so download them soon after the run.

4. Copy `analytics/results/traffic/live/datasets/live/` to `analytics/datasets/live/` and commit the gzip traces.
5. Copy the rows of `results_log.md` into the Linux and Windows tables of `Result_Log.md`. Then compare with the hypothesis and
   freeze the demo configuration.

# Mock sweep through the backend

The first analysis: one-hour mock traces (`mixed` profile) fed through the real ingest endpoints, and X and Y
read back from the database.

| File | Purpose |
|---|---|
| `run_sweep.py` | Calls `Monitoring.Agent mock-feed` once per configuration (seeds, flush intervals, filters, epsilon levels) and writes the manifest `results/runs.csv` |
| `sql/x_by_metric.sql` | X per run and metric kind from `telemetry.batch_series`: streams only, with sections, and the metric's share of the full body |
| `sql/x_full_body_by_run.sql` | X of the whole body from `telemetry.ingest_batch.payload_bytes`, heartbeat batches separate |
| `sql/sample_counts.sql`, `sql/samples_by_host.sql` | Stored samples for Y and for the run-start marker count |
| `metrics.py` | Y_max, Y_norm, MAE, RMSE, the reconstruction rule check, and every table |
| `report.py` | Loads one sweep and writes `results/tables/*.csv`, `results/tables/results_log.md`, `results/plots/*.png` |

The SQL takes the parameter `:sweep_prefix` (for example `sweep-20261016T120000-`) and also runs in DataGrip.

## Run guide: mock sweep

1. Start the database (`docker compose -f docker-compose.yml -f docker-compose.dev.yml up -d db`) and the backend
   in Development on `http://localhost:5103` with `Enrollment__RateLimitPerMinute=1000` in its environment (every run
   enrolls two hosts, the default limit is 10 per minute). A clean database is not required: a sweep is selected by its ID.
2. `pip install -r analytics/requirements.txt`
3. `python analytics/run_sweep.py` (99 runs by default, `--dry-run` lists them). `--profile`, `--filters`, and
   `--traces-dir` select another load profile, a subset of filters, and where the trace is written.
4. Set `ANALYTICS_DB_URL` (for example `postgresql+psycopg2://USER:PASSWORD@127.0.0.1:5432/monitoring`) and run
   `python analytics/report.py`. It analyses the most recent sweep of the manifest.

## Measurement notes

- Each mock-feed run creates its own pair of hosts, `<run>-raw` on the raw endpoint (level 2) and `<run>-<filter>`
  on the optimized endpoint, so X compares two real bodies with identical framing.
- Y compares the samples the backend stored (reconstructed by `SignalReconstructor`) with the exported original
  trace. `rule_deviation` recomputes every stored reconstructed point from the stored knots with the same rule
  (linear for Swing and pass-through, step-hold for Deadband) and must be 0.
- Epsilon is a percent of the value range of each seed's trace, rounded to float32. One `--epsilon-net` covers
  both network directions and uses the smaller of the two ranges.

# Tests

```
python -m unittest discover -s analytics/tests
```

They use synthetic data only: no database, backend, or agent build is needed.

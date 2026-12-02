# Mock sweep through the backend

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

# Traffic analysis: dataset and live run

This part answers the research question with two independent sources. Each one has idle and load profiles,
and each is reported per metric with X next to Y:

- **Dataset**: a deterministic 30-day trace at 1 Hz per load profile, replayed offline through every level. Results are bytes per host and day; any longer period is that number multiplied.
- **Live**: about 24 hours on fresh GitHub-hosted Linux and Windows runners. On each runner a raw agent
  (level 2) and a swing agent (level 4) run side by side on the same host.

Only the agent's traffic is compared, as HTTP body bytes with headers and TLS excluded. Storage size is out
of scope because the backend stores the reconstructed 1 Hz series for every algorithm (decision A41).

| File | Purpose |
|---|---|
| `replay_sweep.py` | Generates the 30-day traces into `datasets/mock-<profile>-seed<seed>/` with `manifest.json`, then runs `Monitoring.Agent replay` over the grid. Writes `results/traffic/<sweep>/replay-*.csv` |
| `dataset_report.py` | Turns a replay sweep into tables, plots, and Results log rows. With `--db-sweep` it checks the replay against what the backend stored for the same trace |
| `live_report.py` | Turns the artifacts of `.github/workflows/live.yml` into the measured and replayed tables, and copies the live traces for `datasets/live/` |
| `traffic.py`, `traffic_plots.py` | Pure calculations and figures shared by both reports |
| `datasets/` | Dataset and live traces. See `datasets/README.md` for what is committed |
| `../tests/e2e/load_profile.py` | Idle and load activities on a live runner: CPU, memory, disk, and rate-limited HTTP downloads from the Microsoft CDN |
| `../tests/e2e/live_segment.sh`, `live_segment.ps1` | One live segment on a Linux or Windows runner |

The levels follow `COURSEWORK_CONTEXT.md` B3:

| Level | Format |
|---|---|
| 1 | JSON, estimated from the trace |
| 2 | Raw binary, 16 bytes per point in the same envelope |
| 3 | Gorilla only, Y = 0 |
| 4 | Swing or Deadband plus Gorilla, Y_max <= epsilon |

X is `(1 - bytes / level 2 bytes) * 100`. It is reported in three forms:
- `x_streams`: Gorilla streams only (codec efficiency);
- `x_full_body`: the metric's share of the HTTP body, with each batch header split over its sections;
- per configuration: the whole body.

Y_max, Y_norm, MAE, and RMSE compare the reconstruction made by `SignalReconstructor` with the original trace
point for point. `violations.csv` must be empty.

## Run guide: dataset

Run the commands from the repository root. No backend is needed for steps 1 to 4.

1. Install the analysis packages (once):

   ```
   pip install -r analytics/requirements.txt
   ```

2. Generate the three 30-day traces and replay them through the grid: raw, Gorilla, Swing, and Deadband, with
   epsilon at 0.1, 0.5, 1, 2, and 5 % of the range and flush intervals of 10, 20, and 30 s.

   ```
   python analytics/replay_sweep.py --sweep-id dataset
   ```

   About 0.9 GB of traces are written to `analytics/datasets/`, about 300 MB and 12.9 million points per profile.
   On the development machine, generating and replaying the trace of one profile took 45 s, so all three take
   about 2 to 3 minutes. A trace that already exists and matches its manifest is reused.

3. Build the report:

   ```
   python analytics/dataset_report.py --sweep-id dataset
   ```

   The output goes to `analytics/results/traffic/dataset/report/`:
   - `levels.csv` and `levels.png`: bytes per day of one host for levels 1 to 4, with X;
   - `metrics.csv`: X and Y per metric at the reference configuration (flush 30 s, Swing at 1 %);
   - `tradeoff.csv` and `tradeoff-<profile>.png`: X and Y for every epsilon;
   - `flush.csv` and `flush.png`;
   - `fleet.csv`: the same levels for 1000 hosts (`--hosts`);
   - `violations.csv`: must be empty. The script exits with 1 otherwise;
   - `results_log.md`.

4. Copy the rows of `results_log.md` into the Results log of `GOAL.md`.

5. Optional, recommended once: check that the backend stores exactly what the replay counts. This feeds a whole trace
   through the real ingest endpoints. Each run sends the trace to two new hosts, `-raw` and `-swing`.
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
   - **Run time:** one run took about 106 s per simulated day on the development machine, so allow about 55 minutes per
     profile and filter for a 30-day trace.
   - **Disk:** about 26 million samples per run (two hosts).
   - **Other profiles:** repeat with `--profile idle` or `--profile mixed` if needed.
   - **Avoid** `report.py` on a 30-day sweep: it loads every stored sample into memory.

6. Commit the `manifest.json` files. The 30-day traces are gitignored; publish them separately (see
   `datasets/README.md`).

## Run guide: live (about 24 h on real runners)

1. **Smoke run.** Open a pull request with the change and add the label `live-smoke`. The workflow runs 2
   segments of 10 minutes per OS (idle, then load) and the report job. Check three things:
   - every job is green;
   - the `live-report` artifact holds `measured.csv` and `levels.png`;
   - the network peak in `live-linux-seg2/swing-trace.csv` (metric 4 and 5) is the scale for the live network
     epsilon. 1 % of the load peak is the intended value. The default of 50 000 B/s is a placeholder.
2. **Full run.** Merge to `main`, because GitHub dispatches only workflows that exist on the default branch.
   Then start the run:

   ```
   gh workflow run live.yml --ref main -f eps_net=<value from step 1>
   ```

   Or start it from the Actions tab: live, then Run workflow. Defaults:
   - five segments of 290 minutes: idle, load, idle, load, idle;
   - epsilon 1 percentage point for cpu, mem, and disk;
   - network load from rate-limited downloads of the .NET SDK on the Microsoft CDN (speed-test services refuse
     GitHub runners; there is no upload).

   Linux and Windows run in parallel, so the whole run takes about 25 hours.
3. **Get the report:**

   ```
   gh run download <run id> -n live-report -D analytics/results/traffic/live
   ```

   Or download every artifact and rebuild it locally after `dotnet build src/Monitoring.Agent`:

   ```
   gh run download <run id> -p "live-*-seg*" -D live-artifacts
   ```

   ```
   python analytics/live_report.py --artifacts live-artifacts --out analytics/results/traffic/live
   ```

   The report holds:
   - `measured.csv`: bytes per day of the raw and the swing agent, and X between them;
   - `measured_y.csv`: Y of the stored samples against the agent's trace;
   - the same replay tables and figures as the dataset report. The reference is epsilon at 1 % of each
     series' range, as in the dataset, so both sources report X at the same error bound (`--setting abs`
     switches to the agents' own epsilons). The measured X between the two agents confirms it on real traffic.

   `violations.csv` must be empty, and `measured_y.csv` must have no missing points.
4. Copy `analytics/results/traffic/live/datasets/live/` to `analytics/datasets/live/` and commit the gzip traces.
5. Copy `results_log.md` into the Results log of `GOAL.md`. Then compare with the hypothesis and
   freeze the demo configuration.

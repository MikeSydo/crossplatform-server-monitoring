# Workflows

Two GitHub Actions workflows. Both run on fresh GitHub-hosted runners: every run builds its own database, backend,
and agents, and the runners are destroyed afterwards.

| Workflow | What it checks | How it starts | Duration |
|---|---|---|---|
| `e2e.yml` | Tests, the mock analysis, and a real agent on Linux and Windows checked against its own trace | by hand, a push to `dev`, or the `e2e` label on a pull request | about 1 hour |
| `live.yml` | The traffic analysis on real servers: how many bytes the agent saves under idle and load, and the error of the redrawn charts | by hand (full run), or the `live-smoke` label on a pull request (short run) | about 25 hours, or 25 minutes |

The rest of this file is about `live.yml`. What it measures and how the numbers are computed is in
`analytics/README.md`; the results go to `Result_Log.md`.

## What the live workflow does

The goal is to measure the agent's traffic on real machines for about a day, under both idle and load, on Linux and
Windows.

**Two agents on one machine.** Each runner runs two agents side by side:
- a **raw** agent that sends every point as 16 bytes, the baseline;
- a **swing** agent that sends through the reduction pipeline (Swing filter plus Gorilla).

Both read the same machine at the same time, so they see the same signal. The difference in the bytes they send is
the measured saving. Both also record their own 1 Hz trace, so the analysis can replay the real signal offline
through every filter and error bound.

**Why the day is split into segments.** A job on a GitHub-hosted runner lasts at most 6 hours. So the day is a chain
of segments: each segment is one job on a fresh runner, about 5 hours long. The segments of one OS run one after
another (`max-parallel: 1`), and Linux and Windows run in parallel.

```text
plan --+--> linux seg 1 (idle) --> seg 2 (load) --> seg 3 (idle) --> seg 4 (load) --> seg 5 (idle) --+--> report
       |                                                                                             |
       +--> windows seg 1 (idle) -> seg 2 (load) -> seg 3 (idle) -> seg 4 (load) -> seg 5 (idle) ----+
```

| Job | What it does |
|---|---|
| `plan` | Reads the inputs and turns them into the list of segments |
| `linux` | One job per segment on `ubuntu-24.04`, one after another |
| `windows` | One job per segment on `windows-2025`, one after another |
| `report` | Downloads every segment and builds the tables and figures with `analytics/live_report.py` |

**One segment, step by step** (`tests/e2e/live_segment.sh` on Linux, `tests/e2e/live_segment.ps1` on Windows):
1. Build the solution in Release.
2. Start the database and the backend in Development. Linux uses `docker-compose.test.yml`; Windows installs
   TimescaleDB 2.22.1 into the runner's PostgreSQL 17 and runs the backend natively.
3. Create two hosts and enroll the raw agent and the swing agent, each with its own state directory and trace
   recording. On Windows both agents run as Windows services, so they stop gracefully like on Linux.
4. Run `tests/e2e/load_profile.py` for the segment's length. It is the segment's timer:
   - **idle**: it only waits, and the agents measure the machine at rest;
   - **load**: it runs a seeded schedule of CPU work, memory growth and release, disk writes and cleanup, and
     rate-limited HTTP downloads from the Microsoft CDN, with short pauses between them.
5. Stop both agents; each seals its final batch.
6. Export what the backend stored for each agent (batches, per-metric counters, samples) and copy each agent's trace.
7. Check each agent with `tests/e2e/compare_agent_trace.py`: every measured point stored, none extra, and the
   error within epsilon. Check that no agent token appears in any log.
8. Upload everything as the artifact `live-<os>-seg<N>`.

A segment fails if a check fails; the other segments still run, and the report is still built.

## Running it

### Before the first run

- **The label.** The short run starts when a pull request gets the label `live-smoke`. Create it once:

  ```powershell
  gh label create live-smoke --description "Short live traffic run (2 x 10 min per OS)"
  ```

- **The default branch.** GitHub starts a workflow by hand only if the workflow file exists on the default branch
  (`main`). Until `live.yml` is merged there, only the label works.
- **Actions minutes.** The repository is public, so GitHub-hosted runners cost nothing. A full run takes about
  24 hours of Linux and 24 hours of Windows runner time.

### 1. The short run (about 25 minutes)

It checks the whole chain before a day-long run: 2 segments of 10 minutes per OS (idle, then load), then the report.

```powershell
gh pr edit <pull request number> --add-label live-smoke
```

While the label stays on the pull request, every new commit pushed to it starts the short run again. Remove the
label to stop that:

```powershell
gh pr edit <pull request number> --remove-label live-smoke
```

What to check:
- every job is green;
- the `live-report` artifact holds `measured.csv`, `levels.png`, and an empty `violations.csv`;
- the network peak under load: the largest value of metrics 4 and 5 in `live-linux-seg2/swing-trace.csv`. The
  network epsilon of the full run is 1 % of that peak. The short runs so far measured about 11 MB/s, so 110000 B/s.

### 2. The full run (about 25 hours)

```powershell
gh workflow run live.yml --ref main -f eps_net=110000
```

Or open the Actions tab, choose **live**, then **Run workflow**. The inputs:

| Input | Meaning | Default |
|---|---|---|
| `profiles` | The load profile of each segment in order, `idle` or `load`, comma-separated | `idle,load,idle,load,idle` |
| `minutes` | Minutes of data per segment, at most 300 so a job fits in 6 hours with its setup | `290` |
| `eps_cpu`, `eps_mem`, `eps_disk` | The swing agent's error bound for CPU, memory, and disk, in percentage points | `1` |
| `eps_net` | The swing agent's error bound for the network, in bytes per second | `50000` (set it from the short run) |
| `download_url` | Where the load activities download from, at a limited rate | the .NET SDK on the Microsoft CDN |

The agents' epsilons only affect the measured traffic between the two agents. The headline figures replay the
recorded trace at an error bound of 1 % of each metric's range, the same definition as the dataset.

Follow the run:

```powershell
gh run list --workflow live.yml --limit 1
```

```powershell
gh run watch
```

Every segment of a run checks out the commit the run started from, so pushing to `main` while a run is going does
not change it. Note that commit (`gh run view <run id>`) next to the results, so the numbers can be tied to the code
that produced them.

### 3. Getting the results

GitHub keeps the artifacts for 90 days, so download them soon after the run.

Only the report:

```powershell
gh run download <run id> -n live-report -D analytics/results/traffic/live
```

Or every segment, to rebuild the report locally (after `dotnet build src/Monitoring.Agent`):

```powershell
gh run download <run id> -p "live-*-seg*" -D live-artifacts
```

```powershell
python analytics/live_report.py --artifacts live-artifacts --out analytics/results/traffic/live
```

The report folder holds:

| File | What it is |
|---|---|
| `measured.csv` | Bytes per day of the raw and the swing agent per OS and profile, and the saving X between them |
| `measured_y.csv` | The error of the points the backend stored, against the swing agent's own trace |
| `levels.csv`, `levels.png` | Bytes per day for JSON, raw, Gorilla alone, and Gorilla with Swing or Deadband |
| `metrics.csv` | X and the error per metric at the reference configuration |
| `tradeoff-<os>-<profile>.png`, `flush.png` | X against the error bound and against the flush interval |
| `violations.csv` | Every bound violation or missing point; it must be empty |
| `results_log.md` | Rows to paste into the Linux and Windows tables of `Result_Log.md` |
| `datasets/live/` | The agents' traces as gzip, to commit to `analytics/datasets/live/` |

Then:
1. Copy `datasets/live/` into `analytics/datasets/live/` and commit the traces.
2. Paste the rows of `results_log.md` into the Linux and Windows tables of `Result_Log.md`, replacing the rows of
   the previous run, and update the summary tables there and in `README.md`.

## When something fails

| Symptom | Cause and fix |
|---|---|
| `gh pr edit --add-label` fails with "not found" | The label does not exist yet. Create it (see "Before the first run") |
| `gh workflow run` says the workflow was not found | `live.yml` is not on the default branch yet. Merge it to `main` first |
| A segment fails at `compare_agent_trace.py` with "extra" points | The backend stored a second the agent never measured outside a missed tick. A redrawn second inside a missed tick is expected and counted as "filled", not as an error |
| Downloads fail with 403 in `load.log` | The download URL refuses GitHub runners (speed-test services do). Leave `download_url` empty to use the Microsoft CDN |
| `deadlock detected` in the backend log | Two agents wrote a new TimescaleDB chunk at the same moment. The backend retries the transaction, so no data is lost |
| The report job fails | Download its artifacts and run `analytics/live_report.py` locally; its output names the check that failed (`violations.csv`, `measured_y.csv`) |
| A segment hits the 355-minute timeout | Lower `minutes`: the build, the database, and the export also take time inside each job, more on Windows |

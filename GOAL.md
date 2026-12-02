# GOAL.md

Goal and progress tracker. Read this file first to learn what is done and what is next. Scope, protocol, and research definitions stay in `COURSEWORK_CONTEXT.md`. Design detail is in `ARCHITECTURE.md` and `TELEMETRY_PIPELINE.md`. Rules are in `AGENTS.md`.

## How to use this file (for AI tools and the team)

- Work on the first section whose status is not `done`. Do not start a later section until the developer confirms the gate of the current one.
- Tick a task (`[x]`) only after it is verified: code builds, relevant tests pass, and the check named in the task was run. Add one line of evidence in the Progress log.
- When a task changes scope, a contract, or a decision, update the detail documents too and record the decision in the Decisions log.
- Keep `Current focus` accurate. Update the section `Status` line (`not started`, `in progress`, `done`).
- Do not invent tasks silently. Ask the developer before adding scope.
- Temporary shortcuts (open endpoints, dev seeds) are marked `TODO(<section>)` in code (for example `TODO(user-auth)`) and listed under Temporary shortcuts below, so they cannot be forgotten.

## Goal

Deliver before the coursework defense a working cross-platform monitoring system with measured results:

1. An agent that collects CPU, RAM, disk, and network metrics, reduces telemetry at the source (error-bounded filter, anchors, Gorilla), and sends it to a backend.
2. A backend that authenticates agents, decodes and stores data in PostgreSQL + TimescaleDB, and serves it to a web UI.
3. A web UI for host status and metric charts, behind user authentication with roles.
4. Evidence for the research question in `COURSEWORK_CONTEXT.md` B1: traffic reduction X per metric type, always reported together with the error Y_max <= epsilon.

Priority order if time runs out: sections 1 to 3 are the coursework core (pipeline, storage, measured results). Sections 4 and 5 make it a usable system. Section 6 is optional polish.

## Current focus

- Section: 3 (traffic analysis), resumed on developer request after section 4. Tooling is done (3.1, 3.3); the dataset run is done; the day-long live run is the developer's (guide in `analytics/README.md`)
- Next task: 3.2 (live run with `.github/workflows/live.yml`), then 3.4 to 3.8 from its artifacts and the dataset. Section 5 follows
- Blockers: none. On the development Windows machine the legacy performance counters are damaged (`lodctr /R` as administrator fixes them); the e2e Windows runner is not affected

## Overview

| # | Name | Status | Gate to the next section |
|---|---|---|---|
| 1 | Minimal backend, mock data, two ingest variants, primary analysis | done | Tests pass, both endpoints store correct data, primary analysis recorded |
| 2 | Agent and agent authentication | done | Real agent enrolls, sends batches, data stored correctly |
| 3 | Secondary analysis on real agent data | in progress | Final demo numbers recorded |
| 4 | Minimal frontend without user authentication | done | Host list and charts work against real data |
| 5 | User authentication, roles, enrollment and users screens | not started | Login, roles, and lockdown of open endpoints verified |
| 6 | Deployment and distribution (if time allows) | not started | Install and run from published artifacts |

---

## 1. Minimal backend, mock data, two ingest variants, primary analysis

Status: done

Purpose: prove the pipeline and the storage with deterministic mock data before any real agent exists. If sections 2 to 4 run out of time, the primary analysis alone must be enough to present the research result.

Tasks:

- [x] 1.1 Clean the scaffold: remove `Class1.cs` and `UnitTest1.cs`, create the `Monitoring.Shared` folders from `ARCHITECTURE.md` section 10.
- [x] 1.2 `docker-compose.yml` with the `db` service (TimescaleDB, pinned tag, health check, volume) and `.env.example`.
- [x] 1.3 Shared: `MetricPoint`, `MetricKind`, `BitWriter`, `BitReader` with round-trip tests.
- [x] 1.4 Shared: Gorilla encoder state, encoder, decoder with the boundary tests from `TELEMETRY_PIPELINE.md` section 9.
- [x] 1.5 Shared: `ILossyFilter`, `SwingFilter`, `DeadbandFilter`, `PassThroughFilter`, `AnchorPolicy`, `SignalReconstructor`, with error-bound tests (Y_max <= epsilon) including anchors and the Deadband counterexample.
- [x] 1.6 Shared: `AlgorithmId`, `BatchHeader`, `SeriesSection`, `BatchEnvelope` (write and parse) with round-trip and rejection tests. Include the raw-binary algorithm for the baseline endpoint and batches with zero series sections (idle heartbeat, decision A12).
- [x] 1.7 Backend: `MonitoringDbContext`, entities, and migrations for the `telemetry` schema and the minimal `app.host`, hypertable and compression via raw SQL, lookup seed (`metric_kind`, `codec_algorithm`). Verify on a clean database.
- [x] 1.8 Backend: ingest service and the optimized endpoint `POST /api/agent/batches`: validate, decode, reconstruct by algorithm ID, store samples and per-series counters, idempotent by batch ID, one transaction. A batch with zero series is accepted and only updates `host.last_seen_at`.
- [x] 1.9 Backend: baseline endpoint `POST /api/agent/batches/raw`: the same envelope with the raw-binary algorithm (16 bytes per point, no filter, no Gorilla), the same storage path and counters, so X is measured between two real endpoints.
- [x] 1.10 Mock data: deterministic generator of CPU, RAM, disk, and network traces (fixed seeds, steps, noise, plateaus, gaps) and the feeder from decision A8. It sends the same trace to both endpoints as two dev hosts (raw and optimized) and exports the original trace to `analytics/results/traces` for the error calculation.
- [x] 1.11 Dev host seeding, no authentication. Mark `TODO(agent-auth)`.
- [x] 1.12 Backend tests: valid batch on both endpoints, invalid payload, truncated stream, unknown algorithm, duplicate batch ID, host mismatch, zero-series batch, raw and optimized reconstruction equal within epsilon.
- [x] 1.13 Verification run: build, all tests, feed the mock trace, check row counts, `payload_bytes`, and counters in the database.
- [x] 1.14 Primary analysis (outside the application, in `analytics/`): SQL for X per metric kind from `payload_bytes` and from streams only, Python notebook for Y_max, Y_norm, MAE, RMSE against the exported original traces, sweep over epsilon and filter (Swing, Deadband, none), flush interval comparison (10, 20, 30 s), plots, and a short written summary in the Results log.

Exit criteria:

- All unit and backend tests pass and the error bound holds for every reported configuration.
- Both endpoints store identical-quality data and the counters allow the X calculation by SQL.
- Primary analysis recorded in the Results log with X next to Y for each metric type.

---

## 2. Agent and agent authentication

Status: done. Started on developer request before 1.14 was closed (decision A28). Start condition: the pipeline works and the API stores data correctly.

Tasks:

- [x] 2.1 Agent project skeleton: `Program.cs` modes `run` and `enroll`, `AgentOptions`, systemd and Windows Service hosting.
- [x] 2.2 Linux collectors behind `IMetricCollector`: CPU, RAM, network from `/proc`, disk via `DriveInfo`. Pure parsers with fixture tests (first tick, counter reset, wraparound, zero elapsed time).
- [x] 2.3 Windows collectors through PDH and memory API, behind the same interface. Parser or wrapper tests that need no Windows API.
- [x] 2.4 `SeriesPipeline` per metric (filter, anchor, Gorilla), `FilterFactory`, `BatchAssembler`. Reuse what section 1 created.
- [x] 2.5 Transport: `BatchSender`, backoff with jitter, response handling (2xx, 400, 401, 429, 5xx). Reuse the section 1 feeder code where possible. Idle heartbeat per decision A12: if no batch was sent for `T_max`, seal an empty batch at the next flush tick, with a test that covers a collector failure.
- [x] 2.6 Outbox: in-memory ring first, then SQLite outbox (should-have). Ordered replay after network loss.
- [x] 2.7 Backend: agent authentication. `AgentToken` scheme and handler, token cache, `SecretHasher`, host ID claim check against the envelope, revocation. Remove `TODO(agent-auth)` open ingest.
- [x] 2.8 Backend: enrollment. Host creation and one-time code, `POST /api/agent/enroll`, hashed storage, code consumption in one transaction. Host creation without a UI follows decision A9.
- [x] 2.9 Agent: `enroll` command and credential stores (file mode 0600, DPAPI). Token never logged.
- [x] 2.10 Agent: optional local trace recording (raw 1 Hz samples to CSV) so the traffic analysis can compute Y on real data.
- [x] 2.11 Tests: backend agent authentication (valid, missing, revoked, wrong host, cross-channel misuse), enrollment (valid, used, expired, concurrent redeem).
- [x] 2.12 End to end on Linux: enroll an agent, run for at least one hour, check stored data, `payload_bytes`, and counters. Repeat a short run on Windows.

Exit criteria:

- A real agent enrolls with a one-time code and sends batches with its token, and unauthenticated or wrong-host ingest is rejected.
- Stored real data matches the agent's local trace within epsilon.
- No raw token or code appears in logs.

---

## 3. Traffic analysis on datasets and real agents

Status: in progress. Resumed after section 4 on developer request. Scope: traffic of the agent only (X next to Y); storage size is not compared, because the backend stores the reconstructed 1 Hz series for every algorithm.

Experiment matrix (3.1):

| Source | Signal | Profiles | Configurations |
|---|---|---|---|
| Dataset | `MockTraceGenerator`, seed 42, 30 days (2 592 000 s) per profile (decision A40) | idle, load, mixed | Offline replay (A39): raw, Gorilla, Swing, Deadband x epsilon 0.1, 0.5, 1, 2, 5 % of the range x flush 10, 20, 30 s. Through the backend: Swing and Gorilla at 1 %, flush 30 s, as a check that the stored bytes equal the replay |
| Live | GitHub-hosted `ubuntu-24.04` and `windows-2025`, 5 segments of 290 min (about 24 h) per OS, a raw and a swing agent side by side (decision A41) | idle, load, idle, load, idle (`tests/e2e/load_profile.py`) | Measured: raw agent (level 2, A38) against the swing agent, flush 30 s, epsilon 1 pp for cpu, mem, disk and 50 000 B/s for net (adjust after the smoke run). Replayed: the swing agent's trace through the same grid as the dataset plus the live epsilons |

The reference configuration for the written work is flush 30 s with Swing at 1 % of the range (dataset) or the live epsilons (live).

Tasks:

- [x] 3.1 Define the experiment matrix: metrics, filters, epsilon values per metric, flush intervals, run duration, load profiles (idle, CPU load, network transfer, memory growth).
- [ ] 3.2 Run the agent on Linux (primary) and Windows (secondary) with trace recording on, long enough for each profile. Save the recorded traces in `analytics/results/traces`.
- [x] 3.3 Offline replay: run every filter and epsilon over the recorded traces with the shared code to fill the configurations that were not run live.
- [ ] 3.4 SQL and notebook analysis for X, Y_max, Y_norm, MAE, RMSE per metric type. State whether HTTP headers are included (they are not).
- [ ] 3.5 Compare baseline levels 1 to 4 from `COURSEWORK_CONTEXT.md` B3 on the same traces (level 1 JSON only if its estimate is needed for the written work).
- [ ] 3.6 Compare with the working hypothesis in B1 and explain deviations.
- [ ] 3.7 Trade-off plots for the written work and the demo (epsilon versus X, per metric).
- [ ] 3.8 Record final figures in the Results log and freeze the demo configuration.

Exit criteria:

- Final numbers exist for every metric type, each X reported with its Y.
- The demo configuration (epsilon values, filter, flush interval) is fixed and recorded.

---

## 4. Minimal frontend without user authentication

Status: done. Started on developer request without the section 3 gate (decision A34).

Tasks:

- [x] 4.1 `Monitoring.Web` scaffold: Vite, React, TypeScript strict, MUI theme, ESLint, Vitest, Testing Library, `react-router`, `@mui/x-charts`.
- [x] 4.2 API client layer (same origin, error types) and DTO types matching `Monitoring.Shared/Contracts`.
- [x] 4.3 Backend: read endpoints `GET /api/hosts`, `GET /api/hosts/{id}`, latest values, metric series with `time_bucket` and `maxPoints`. Open for now, marked `TODO(user-auth)`.
- [x] 4.4 Host list page with online and offline status and polling.
- [x] 4.5 Host detail page with current values and time-series charts, gaps shown as breaks, time range selector.
- [x] 4.6 Loading, error, and empty states. Component tests for each page.
- [x] 4.7 `Dockerfile` that builds the SPA into the backend `wwwroot`, and the `backend` service in `docker-compose.yml`. One command starts db and backend.
- [x] 4.8 Check with a running agent: status flips to offline when the agent stops, charts match stored data.
- [x] 4.9 Development-only permanent host deletion in a Danger zone, with exact display-name confirmation and transactional removal of all host data.

Exit criteria:

- Host list and charts work against real agent data through the compose stack.
- Frontend tests and the production build pass.

---

## 5. User authentication, roles, enrollment and users screens

Status: not started. Start only after the section 4 gate. Agent authentication is already done in section 2.

Tasks:

- [ ] 5.1 Backend: `app_user` table and migration, `PasswordHasher`, cookie scheme, antiforgery, login rate limit, `security_stamp` validation.
- [ ] 5.2 Backend: `AdminOnly` and `ViewerOrAdmin` policies applied to endpoint groups per the matrix in `ARCHITECTURE.md` section 3. Bootstrap Admin seeder.
- [ ] 5.3 Backend: lock down every endpoint marked `TODO(user-auth)` (host creation, enrollment codes, read endpoints, revoke, archive, unarchive, permanent delete).
- [ ] 5.4 Backend: `/api/auth/login`, `/api/auth/logout`, `/api/auth/me`, and users endpoints with the last-Admin and self-disable protections.
- [ ] 5.5 Frontend: auth context, login page, `RequireAuth`, `RequireAdmin`, 401 and 403 handling, `X-XSRF-TOKEN`.
- [ ] 5.6 Frontend: enrollment screen (create host, show the one-time code once, copy the agent command), revoke and archive actions.
- [ ] 5.7 Frontend: users screen (create user, set role, disable).
- [ ] 5.8 Tests: role matrix (Viewer gets 403 on Admin routes), cross-channel misuse, missing antiforgery header, disabled user, expired session.
- [ ] 5.9 End to end: fresh compose start, bootstrap login, create host, enroll an agent through the UI flow, view charts as Viewer.

Exit criteria:

- Every route in the authorization matrix behaves as specified.
- No open endpoint remains from the temporary shortcuts list.

---

## 6. Deployment and distribution (if time allows)

Status: not started. Start only if sections 1 to 5 are done before the defense.

Goal: anyone can run the central application from a registry image and install the agent with a one-line command, similar to Jenkins.

Tasks:

- [ ] 6.1 Set up the agent distribution channels from decision A10.
- [ ] 6.2 Agent build: self-contained single-file publish for `linux-x64`, `linux-arm64`, `win-x64`, with a version number and SHA-256 checksums.
- [ ] 6.3 Linux install script (`curl ... | sh`): download, verify checksum, create the service user, install the systemd unit, run `agent enroll`.
- [ ] 6.4 Windows install path (PowerShell script, and winget or Scoop if feasible): install, register the Windows Service, enroll.
- [ ] 6.5 Backend image published to a container registry (for example GHCR) with version tags, and a ready `docker-compose.yml` for end users.
- [ ] 6.6 CI workflow: build and test on push, publish the image and release assets on a version tag.
- [ ] 6.7 README quick start: run the server with one command, install an agent with one command, first login.
- [ ] 6.8 Clean-machine check: install from published artifacts only.

Exit criteria:

- The server starts from the published image with one command and an agent installs and enrolls from the published artifacts.

---

## Decisions log

| ID | Decision | Date |
|---|---|---|
| A1 | One database, two schemas (`app`, `telemetry`) | 2026-10-10 |
| A2 | Global roles Admin and Viewer, no per-host access | 2026-10-10 |
| A3 | Web UI uses cookie sessions, agents use a separate opaque agent token | 2026-10-10 |
| A4 | Enrollment by one-time code exchanged for a long-lived secret | 2026-10-10 |
| A5 | Reconstruction method follows the algorithm ID (linear for Swing, step-hold for Deadband) | 2026-10-10 |
| A6 | Approved: `react-router`, `@mui/x-charts`, Vitest, Testing Library, EF Core, `PasswordHasher`, per-series envelope sections, users screen | 2026-10-10 |
| A7 | Work order: pipeline and storage with mock data, agent, real-data analysis, frontend, user auth, deployment | 2026-10-10 |
| A8 | Mock feeder is a `mock-feed` command in `Monitoring.Agent` that reuses `SeriesPipeline`, `BatchAssembler`, and `BatchSender`. No new project | 2026-10-10 |
| A9 | While agent authentication is built (section 2), hosts and enrollment codes are created through a temporary open `POST /api/hosts` (development only), locked down in task 5.3 | 2026-10-10 |
| A10 | Agent is distributed through GitHub Releases with install scripts for Linux and Windows. winget and Scoop only if time remains. The server is published as a container image | 2026-10-10 |
| A11 | The baseline endpoint uses the same envelope as the optimized one with the raw-binary algorithm ID, so both are measured with identical framing. Level 2 by formula (16 bytes times N) stays available from `raw_point_count` | 2026-10-10 |
| A12 | Heartbeat: an empty batch (header only, zero series, 37 bytes) is sent only when no batch was sent for `T_max`. In normal operation anchors already produce data batches, so it covers a live agent whose collectors produce nothing. Host status is Online if any batch arrived within `T_max` + 2 flush intervals | 2026-10-10 |
| A14 | Round-in-range Swing knot values (the value with the fewest significant mantissa bits inside the allowed interval) are approved for the traffic analysis only, as a separate algorithm ID. The error guarantee is unchanged. Text restored from `TELEMETRY_PIPELINE.md` section 8 and the `implement-lossy-filter` skill | 2026-10-12 |
| A15 | Backend tests use `Testcontainers.PostgreSql` (a TimescaleDB container per test run), only in `Monitoring.Tests.Unit` | 2026-10-11 |
| A16 | The database port is not published by `docker-compose.yml`. `docker-compose.dev.yml` publishes `127.0.0.1:5432` for the host-run backend and DataGrip | 2026-10-11 |
| A17 | Protocol v1 numeric IDs: algorithm raw 0, swing 1, deadband 2, gorilla 3. Metric kinds 1 to 5 (cpu.usage, mem.used, disk.used, net.rx, net.tx). Raw stream layout and UUID byte order in `TELEMETRY_PIPELINE.md` section 6 | 2026-10-11 |
| A18 | The series section carries `anchor count` (uint16), so the section grows from 11 to 13 bytes and `batch_series.anchor_count` is filled from the envelope. Protocol version stays 1 because no v1 batch has left the development environment. Per-point anchor flags are not transmitted | 2026-10-12 |
| A19 | Run-start marker: the first knot of every run (pipeline start, first sample after a gap of more than 2 s) is written to the stream twice. The backend does not join it to the knot before it, and it never joins knots more than `T_max` apart. The envelope layout is unchanged and the protocol version stays 1. Detail in `TELEMETRY_PIPELINE.md` section 3 | 2026-10-12 |
| A20 | A series without a knot in a flush window has no section in the batch. Its raw sample count moves to its next section. No batch is sealed when no series has a knot | 2026-10-12 |
| A21 | `metric_sample.kind` is 1 for transmitted knots and 0 for the points reconstructed between them. 2 (anchor) is not written | 2026-10-12 |
| A22 | Protocol v1 stream details fixed by the first implementation: bits most significant first, zero padding, offset-binary delta-of-delta payloads with a 32-bit two's complement wide class, the filter works with the float32 epsilon of the envelope, and `anchor count` counts only `T_max` flushes. Detail in `TELEMETRY_PIPELINE.md` sections 3 to 6 | 2026-10-12 |

| A23 | Agent packages approved: `Microsoft.Extensions.Hosting.Systemd`, `Microsoft.Extensions.Hosting.WindowsServices`, `System.Security.Cryptography.ProtectedData`, `Microsoft.Data.Sqlite` (all 10.0.11) | 2026-10-16 |
| A24 | `mock-feed` creates and enrolls its two hosts through the development host endpoint on every run, named `<name>-raw` and `<name>-<filter>`, and prints names, never host IDs or tokens. The `--host-id` options are gone | 2026-10-16 |
| A25 | `POST /api/hosts/{id}/enrollment-codes` and `POST /api/hosts/{id}/revoke` are open in Development like `POST /api/hosts` (A9), so revocation and re-enrollment can be exercised before user authentication. Locked down in task 5.3 | 2026-10-16 |
| A26 | A valid batch whose envelope host ID differs from the token's `host_id` claim gets 403 `host_mismatch`. The agent treats it like 401 | 2026-10-16 |
| A27 | The idle heartbeat counts from the last sealed batch, not the last sent one. Sealed batches leave in order, so the two agree once the outbox drains | 2026-10-16 |
| A28 | Section 2 started on developer request while task 1.14 (primary analysis) is still open | 2026-10-16 |
| A29 | Analysis scripts in `analytics/` may use numpy, pandas, matplotlib, SQLAlchemy, and psycopg2 (`analytics/requirements.txt`). They are not application dependencies | 2026-10-16 |
| A30 | The analysis folder is `analytics/` (scripts and SQL in git, generated `analytics/results/` gitignored), not `research/`. `mock-feed --out` defaults to `analytics/results/traces` | 2026-10-16 |
| A31 | `docker-compose.test.yml` (project `monitoring-test`, own database) runs the backend in Development and an Ubuntu 24.04 agent that enrolls itself through the open host endpoint. There is no Windows container: the development machine runs Windows 11 Home with the Linux Docker engine, so the Windows agent is tested natively on the host | 2026-10-16 |
| A32 | End-to-end tests run on fresh GitHub-hosted runners (`.github/workflows/e2e.yml`), started by hand or by the `e2e` label on a pull request. Linux: tests, mock sweep with `report.py`, and the Ubuntu agent of `docker-compose.test.yml`. Windows: agent tests, then PostgreSQL 17 of the runner image with the official TimescaleDB 2.22.1 Windows build, the backend, and the Windows agent installed natively. Each real agent is checked against its trace by `tests/e2e/compare_agent_trace.py` | 2026-10-17 |
| A33 | Task 2.12 is accepted with 10 to 15 minute agent runs on the e2e runners (Linux and Windows) instead of one hour on Linux. Longer real-data runs belong to the traffic analysis | 2026-10-17 |
| A34 | Section 3 is skipped on developer request and stays `not started`. Section 4 starts without the section 3 gate | 2026-11-27 |
| A35 | The web UI read endpoints (`GET /api/hosts`, `/api/hosts/{id}`, `/metrics/latest`, `/metrics/{kind}`) are anonymous and mapped only in Development, like A9. A compose backend needs `ASPNETCORE_ENVIRONMENT=Development` (set in `.env`) until user authentication (section 5). Host status is computed at read time with `Hosts:OnlineThresholdSeconds` (default 120) | 2026-11-27 |
| A36 | The minimal web UI has a Create host dialog on top of the development `POST /api/hosts`. It shows the enrollment code once. The full enrollment screen with revoke and archive stays in 5.6 | 2026-11-27 |
| A37 | Permanent host deletion is separate from reversible archive. In Development, any caller can delete a host of any status only by supplying its exact display name; the backend purges all dependent telemetry, enrollment codes, and credentials in one transaction. Typed confirmation is not authorization. Keep the route Development-only until task 5.3 applies Admin authorization | 2026-11-27 |
| A38 | The real agent accepts `Agent:Filter=raw`: each flush window is sealed as 16-byte points (algorithm 0) and sent to `POST /api/agent/batches/raw`, the sender routes every body by its algorithm ID. Baseline level 2 on real data for the live run. Protocol unchanged | 2026-12-02 |
| A39 | Offline replay is the `replay` command of `Monitoring.Agent` (research tooling like `mock-feed`, A8): it runs a trace through `SeriesPipeline`, `BatchAssembler`, `RawBatchAssembler`, and `SignalReconstructor` without a backend and writes byte counters and error sums per configuration and metric. X and Y are computed in `analytics/` | 2026-12-02 |
| A40 | `MockTraceGenerator` has load profiles `mixed` (the original mock trace, byte-identical), `idle`, and `load`. The 30-day traces live in `analytics/datasets/mock-<profile>-seed<seed>/`: `manifest.json` (parameters and SHA-256) is committed, the trace is gitignored and published separately by the developer | 2026-12-02 |
| A41 | The day-long live run is `.github/workflows/live.yml`: per OS a chain of segment jobs on fresh GitHub-hosted runners (a hosted job lasts at most 6 h), each with the backend, a raw and a swing agent side by side (on Windows as services, so they stop gracefully like on Linux), and `tests/e2e/load_profile.py`; a final job runs `analytics/live_report.py`. The reported live X uses the replay of the swing agent's trace at epsilon 1 % of the range, the dataset's definition; the measured X between the two agents confirms it. Dispatched by hand from the default branch, or as a 2 x 10 min smoke run on a pull request labeled `live-smoke`. Live traces are committed gzip in `analytics/datasets/live/`. Storage size is out of scope of the traffic analysis | 2026-12-02 |
| A42 | The ingest transaction is run again (up to 4 attempts, short jittered pause) when PostgreSQL aborts it with a deadlock (40P01) or a serialization failure (40001). The live smoke run showed agents that send at the same moment deadlocking while their first batches create the same new TimescaleDB chunk. The whole transaction rolls back and ingest is idempotent by batch ID, so a rerun is safe | 2026-12-02 |
| A43 | Network load in the live run is a rate-limited HTTP download (5 MiB/s at intensity 1) of the .NET SDK from the Microsoft CDN. Speed-test services refuse GitHub runner addresses, and the run uploads nothing to third-party services; net.tx moves with the acknowledgements of each download | 2026-12-02 |

## Temporary shortcuts

Every item must be removed by the named section. Removed in 2.7 and 2.8: unauthenticated ingest endpoints and dev host seeding.

| Shortcut | Added in | Remove in |
|---|---|---|
| Open host management (create, enrollment codes, revoke, archive, unarchive, and permanent delete), Development only (decisions A9, A25, A37) | 2.8/4.9 | 5.3 |
| Open read endpoints, Development only (decision A35) | 4.3 | 5.3 |

## Results log

Fill one row per analysis run. X is always reported next to Y.

| Date | Analysis | Trace | Metric | Filter | Epsilon | X streams only | X full body | Y_max | Y_norm | Notes |
|---|---|---|---|---|---|---|---|---|---|---|
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | cpu.usage | swing | 0.1445 (1% of range) | 62.2 % | 58.7 % | 0.1445 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | cpu.usage | deadband | 0.1445 (1% of range) | 58.2 % | 54.9 % | 0.1445 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | cpu.usage | gorilla | 0 | 50.2 % | 48.2 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | mem.used | swing | 0.06797 (1% of range) | 98.2 % | 95.7 % | 0.06796 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | mem.used | deadband | 0.06797 (1% of range) | 98.2 % | 95.6 % | 0.0679 | 0.999 % | max Y_max/epsilon 0.999 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | mem.used | gorilla | 0 | 59.5 % | 57.1 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | disk.used | swing | 0.0365 (1% of range) | 98.3 % | 95.8 % | 0.0122 | 0.334 % | max Y_max/epsilon 0.334, hypothesis above |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | disk.used | deadband | 0.0365 (1% of range) | 98.3 % | 95.8 % | 0.03 | 0.822 % | max Y_max/epsilon 0.822 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | disk.used | gorilla | 0 | 94.8 % | 90.9 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | net.rx | swing | 785.3 (1% of range) | 97.6 % | 95.0 % | 785.1 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | net.rx | deadband | 785.3 (1% of range) | 97.7 % | 95.1 % | 785 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | net.rx | gorilla | 0 | 51.2 % | 49.1 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | net.tx | swing | 785.3 (1% of range) | 97.6 % | 95.0 % | 785.2 | 0.946 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | net.tx | deadband | 785.3 (1% of range) | 97.7 % | 95.1 % | 785.1 | 0.945 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | net.tx | gorilla | 0 | 51.2 % | 49.1 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | all 5 series | swing | as above | n/a | 88.0 % | per metric | per metric | 0.858 MB/day against 7.171 MB/day raw |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | all 5 series | deadband | as above | n/a | 87.3 % | per metric | per metric | 0.910 MB/day against 7.171 MB/day raw |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | all 5 series | gorilla | as above | n/a | 58.9 % | per metric | per metric | 2.950 MB/day against 7.171 MB/day raw |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | cpu.usage | swing | 1 (1% of range) | 60.5 % | 57.6 % | 1 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | cpu.usage | deadband | 1 (1% of range) | 58.2 % | 55.6 % | 1 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | cpu.usage | gorilla | 0 | 54.3 % | 52.1 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | mem.used | swing | 0.5532 (1% of range) | 98.2 % | 95.9 % | 0.5413 | 0.978 % | max Y_max/epsilon 0.978, hypothesis above |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | mem.used | deadband | 0.5532 (1% of range) | 96.3 % | 92.7 % | 0.5532 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | mem.used | gorilla | 0 | 57.3 % | 54.9 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | disk.used | swing | 0.3 (1% of range) | 98.2 % | 96.0 % | 0.04751 | 0.158 % | max Y_max/epsilon 0.158, hypothesis above |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | disk.used | deadband | 0.3 (1% of range) | 98.1 % | 95.9 % | 0.3 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | disk.used | gorilla | 0 | 91.0 % | 87.3 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | net.rx | swing | 7.788e+05 (1% of range) | 63.8 % | 60.8 % | 7.788e+05 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | net.rx | deadband | 7.788e+05 (1% of range) | 61.3 % | 58.7 % | 7.788e+05 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | net.rx | gorilla | 0 | 52.6 % | 50.4 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | net.tx | swing | 7.788e+05 (1% of range) | 63.8 % | 60.8 % | 7.788e+05 | 0.999 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | net.tx | deadband | 7.788e+05 (1% of range) | 61.3 % | 58.7 % | 7.788e+05 | 0.999 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | net.tx | gorilla | 0 | 52.5 % | 50.4 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | all 5 series | swing | as above | n/a | 74.3 % | per metric | per metric | 1.846 MB/day against 7.171 MB/day raw |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | all 5 series | deadband | as above | n/a | 72.3 % | per metric | per metric | 1.985 MB/day against 7.171 MB/day raw |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | all 5 series | gorilla | as above | n/a | 59.0 % | per metric | per metric | 2.940 MB/day against 7.171 MB/day raw |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | cpu.usage | swing | 0.9381 (1% of range) | 67.0 % | 63.5 % | 0.9381 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | cpu.usage | deadband | 0.9381 (1% of range) | 63.0 % | 59.7 % | 0.938 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | cpu.usage | gorilla | 0 | 53.6 % | 51.4 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | mem.used | swing | 0.3551 (1% of range) | 98.1 % | 95.6 % | 0.3551 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | mem.used | deadband | 0.3551 (1% of range) | 98.0 % | 95.4 % | 0.3551 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | mem.used | gorilla | 0 | 56.0 % | 53.7 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | disk.used | swing | 0.37 (1% of range) | 98.3 % | 95.9 % | 0.3698 | 0.999 % | max Y_max/epsilon 0.999, hypothesis above |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | disk.used | deadband | 0.37 (1% of range) | 98.3 % | 95.9 % | 0.37 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | disk.used | gorilla | 0 | 94.8 % | 90.9 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | net.rx | swing | 8.537e+04 (1% of range) | 90.6 % | 87.9 % | 8.537e+04 | 0.998 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | net.rx | deadband | 8.537e+04 (1% of range) | 90.7 % | 88.0 % | 8.537e+04 | 0.998 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | net.rx | gorilla | 0 | 68.9 % | 66.1 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | net.tx | swing | 8.537e+04 (1% of range) | 90.6 % | 87.9 % | 8.537e+04 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | net.tx | deadband | 8.537e+04 (1% of range) | 90.7 % | 88.0 % | 8.537e+04 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | net.tx | gorilla | 0 | 68.9 % | 66.0 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | all 5 series | swing | as above | n/a | 86.2 % | per metric | per metric | 0.993 MB/day against 7.171 MB/day raw |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | all 5 series | deadband | as above | n/a | 85.4 % | per metric | per metric | 1.048 MB/day against 7.171 MB/day raw |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | all 5 series | gorilla | as above | n/a | 65.6 % | per metric | per metric | 2.465 MB/day against 7.171 MB/day raw |

## Progress log

One line per verified task: date, task ID, evidence (test names, command, or query).

| Date | Task | Evidence |
|---|---|---|
| 2026-10-11 | 1.1 | `Class1.cs` and `UnitTest1.cs` removed, `dotnet build server-monitoring.sln` gives 0 warnings. Shared folders `Metrics`, `Protocol`, `Contracts` exist, the others appear with their features (`ARCHITECTURE.md` section 10) |
| 2026-10-11 | 1.6 | `dotnet test`: `BatchEnvelopeTests`, `RawPointCodecTests` (round trip for 0, 1, 5 series, bad magic, version, algorithm, truncated header and section, stream beyond body, trailing bytes) |
| 2026-10-11 | 1.7 | `SchemaTests` on a clean `timescale/timescaledb:2.22.1-pg17` container: both migrations apply, 1-day hypertable, compression segmented by `series_id`, 7-day policy, lookup seeds, all 7 foreign keys RESTRICT |
| 2026-10-11 | 1.9 | `RawIngestEndpointTests`: valid batch and counters, duplicate, zero series, unknown and archived host, 15 invalid payload cases, non-monotonic rollback, 415, 413, 405 |
| 2026-10-11 | 1.11 | `MockFeedEndToEndTests.DevHosts_AreSeededInDevelopment` |
| 2026-10-11 | 1.3 (partial) | `MetricPoint` is 16 bytes, `MetricKind` done. `BitWriter` and `BitReader` not started |
| 2026-10-12 | 1.6 (A18) | Series section 13 bytes with `anchor count`, `BatchEnvelopeTests` (layout, anchor above knots rejected), `RawIngestEndpointTests` (anchor cases). `dotnet test`: 110 passed, 0 warnings |
| 2026-10-11 | 1.10 (partial) | `MockTraceGeneratorTests`, `MockFeedEndToEndTests` (trace stored point for point, CSV round trip). Not yet run against the compose database. The optimized feed waits for 1.5 and 1.8 |
| 2026-10-11 | 1.12 (partial) | Raw endpoint cases covered. Optimized endpoint and the reconstruction comparison wait for 1.8 |
| 2026-10-11 | 1.2 (not verified) | `docker-compose.yml` and `docker-compose.dev.yml` written. `.env.example` and the compose run wait for developer-created credentials |
| 2026-10-11 | all above | `dotnet test tests/Monitoring.Tests.Unit`: 104 passed, 0 failed, 0 skipped |
| 2026-10-12 | 1.3 | `BitWriterReaderTests`: widths 1 to 64 at every bit offset, mixed widths across byte and word boundaries, append at a bit position, full buffer, read past the end |
| 2026-10-12 | 1.4 | `GorillaTimestampTests` (every prefix boundary with its bit length, restart gap, delta-of-delta beyond 32 bits), `GorillaValueTests` (window reuse and new window, leading zeros above 31, signed zero, NaN, infinities), `GorillaStreamTests` (seeded round trips, truncation at every length, trailing byte, wrong knot count, full buffer) |
| 2026-10-12 | 1.5 | `FilterErrorBoundTests` (Swing, Deadband, pass-through over 10 traces and 7 epsilon values, Y_max within epsilon), `SwingFilterTests`, `DeadbandFilterTests` (counterexample 10, 10, 10, 10, 20), `AnchorPolicyTests`, `SignalReconstructorTests`, `SeriesPipelineTests` (knots exactly 60 s apart on a flat trace, never more than `T_max` apart, gaps, run-start markers) |
| 2026-10-12 | 1.8 | `OptimizedIngestEndpointTests`: Swing, Deadband, and pass-through batches with kinds 0 and 1 and counters, join to the stored last knot, run-start marker, knots beyond `T_max`, duplicate, zero series, unknown and archived host, 22 invalid payload cases, rollback, 415, 413, 405 |
| 2026-10-12 | 1.10 | `SeriesPipelineTests.MockTrace_IsReconstructedWithinEpsilon_AtExactlyTheOriginalTimestamps`, `BatchAssemblerTests`, `MockFeedEndToEndTests.OptimizedFeed_StoresTheRawSignalWithinEpsilon_AtTheSameTimestamps` for the three algorithms |
| 2026-10-12 | 1.12 | Both endpoints covered as listed. Host ID mismatch between the envelope and the token cannot exist before agent authentication, so it stays with task 2.11. Section 1 covers the unknown and the archived host |
| 2026-10-12 | 1.2, 1.13 | Compose `db` healthy with `docker-compose.dev.yml`. `dotnet build server-monitoring.sln`: 0 warnings. `dotnet test`: 791 passed, 0 failed, 0 skipped. `mock-feed` (seed 42, 3600 s, 30 s flush, Swing, default development epsilon) against the host-run backend: 120 batches and 17897 raw points on each dev host, `payload_bytes` 298592 raw and 52989 optimized, `sum(raw_point_count)` equal per metric, stored timestamps identical on both hosts, largest stored difference per metric below its epsilon |
| 2026-10-16 | fix | Inverted knot check in `BatchAssembler.Seal` fixed (it broke the optimized `mock-feed` after the 1.13 run). `dotnet test`: 791 passed |
| 2026-10-16 | 2.7, 2.8 | Migration `AddAgentEnrollment` (`app.enrollment_code`, `app.agent_credential`, partial unique index on the active credential), `AgentToken` scheme with a 60 s cache, `POST /api/agent/enroll`, open Development host endpoints (A9, A25). `AgentAuthenticationTests`, `EnrollmentEndpointTests`, `TokenFormatTests`, `SchemaTests` (3 migrations, 9 RESTRICT foreign keys) |
| 2026-10-16 | 2.1 to 2.6, 2.9, 2.10 | Agent `run`, `enroll`, `mock-feed` modes, systemd and Windows Service hosting, Linux /proc and Windows PDH collectors, `AgentPipeline`, `OutboxSender`, in-memory and SQLite outbox, credential stores, trace recording. `CollectorParserTests`, `TransportTests`, `OutboxTests`, `AgentPipelineTests` (heartbeat every 60 s with failing collectors, outage is a gap, Y within epsilon), `AgentConfigurationTests` |
| 2026-10-16 | 2.11 | `dotnet build server-monitoring.sln`: 0 warnings. `dotnet test`: 875 passed, 0 failed. User cookie on agent routes gives 401. Agent token on user routes waits for the user routes (5.8) |
| 2026-10-16 | 2.12 (partial) | Windows 11, host-run backend: `mock-feed --duration 600` enrolled its two hosts and sent 20 raw (49944 B) and 20 Swing (8505 B) batches. Real agent enrolled through the open host endpoint (token in DPAPI `credential.dat`) and ran 3.5 min: stored samples equal the local trace timestamps, Y_max 0.449 (cpu, epsilon 0.5), 0.099 (mem, 0.1), 0.004 (disk, 0.05), disk anchors every 60 s. Network collector left out because the machine's legacy PDH counters are missing. The one-hour Linux run is open |
| 2026-10-16 | 2.12 (partial) | `docker-compose.test.yml`: Ubuntu 24.04 agent container enrolled itself and sent 8 batches (1857 B for 1087 raw points) in about 4 min. Stored samples equal the agent trace timestamps, Y_max 0.498 (cpu, epsilon 0.5), 0.100 (mem, 0.1), 0.019 (disk, 0.05), 267 and 628 (net rx and tx, 1000), anchors every 60 s, no errors in the agent log, no token in the backend log. `mock-feed --duration 3600` against the test backend repeated the 1.13 bytes exactly (298592 raw, 52989 Swing) |
| 2026-10-17 | 2.12 | e2e workflow run 38972607935 on `dev` (`00b586b`), both jobs green. Linux (`ubuntu-24.04`): 875 .NET and 23 analytics tests, full 99-run mock sweep with `report.py`, Ubuntu agent 12 min: Y_max 0.496 (cpu, epsilon 0.5), 0.100 (mem, 0.1), 0.045 (disk, 0.05), 251 and 719 (net rx and tx, 1000), no missing or extra points. Windows (`windows-2025`): 754 tests, TimescaleDB 2.22.1 on the runner PostgreSQL 17, native backend, Windows agent 12 min with PDH network counters: Y_max 0.500, 0.100, 0.016, 997, 994, no missing or extra points. No token in any log. Accepted with 10 to 15 minute runs (decision A33) |
| 2026-11-27 | 4.1 to 4.8 | Frontend scaffold (`Monitoring.Web`), API client, anonymous Development read endpoints (4.3, A35), HostList (4.4), HostDetail with charts and current value cards (4.5), loading/empty/error states (4.6), root multi-stage `Dockerfile` and backend compose service (4.7). `dotnet test` (903 passed), `npm run lint` clean, `npm test` (20 passed), `npm run build` succeeds |
| 2026-11-27 | 4.9 | `HostQueryEndpointTests`: deletion across Pending/Online/Offline/Revoked/Archived, exact-name guard, telemetry and credential cleanup, cached-token invalidation, and a compressed TimescaleDB chunk. Full `dotnet test` (915 passed), `npm test` (26 passed), `npm run lint` clean, `npm run build` succeeds |
| 2026-12-02 | 3.1, 3.3 | Experiment matrix in section 3. `Monitoring.Agent replay` (A39), raw agent mode (A38), mock profiles idle and load (A40), `tests/e2e/load_profile.py`, `.github/workflows/live.yml` with `live_segment.sh`/`.ps1` (A41), `analytics/replay_sweep.py`, `dataset_report.py`, `live_report.py`. `dotnet build -warnaserror` (Debug and Release) clean, `dotnet test`: 964 passed (`TraceReplayTests`: replay bytes equal `mock-feed` for every profile and filter, Y_max within epsilon with no missing or extra point for 36 configurations; `RawModeTests`; `MockTraceGeneratorTests.MixedProfile_IsUnchanged`), analytics tests: 37 passed. Replay of the 1 h mixed trace gives the bytes of the first mock sweep exactly (298592 raw, 52989 Swing). One simulated day of the load profile through the backend: stored `payload_bytes` and knot counts equal the replay (`db_check.csv`, 2 of 2 runs). Month replay of one profile: 12.9 million points in 45 s |
| 2026-12-02 | 3.3, 3.4, 3.5, 3.7 (dataset) | `python analytics/replay_sweep.py --sweep-id dataset` and `dataset_report.py`: idle, load, mixed, seed 42, 30-day traces of 12.9 million points each, 36 configurations each, no bound violation, no missing or extra point. Swing at 1 % of the range, flush 30 s: 0.858, 1.846, 0.993 MB per host and day against 7.171 MB raw (X 88.0, 74.3, 86.2 %), Y_norm at most 1 %. Rows in the Results log |
| 2026-12-02 | 3.2 (smoke) | Live run 46863897021 on pull request 5 (`live-smoke`, 2 segments of 10 min per OS): every job green, raw and swing agents on each runner, no missing or extra stored point, Y_max within epsilon for every metric, Windows agents stopped gracefully as services. Found and fixed: speed-test downloads refused with 403 on runners (A43), a 10-minute segment ran only one activity (shorter activities for short segments), ingest deadlocks between the two agents (A42) |
| 2026-12-02 | 3.2 (smoke) | Live run 46882793022 after the fixes: CDN downloads, memory and disk activities ran in the load segments (net.rx peak about 11 MB/s, memory 11 to 54 %), no download failure, no deadlock. The Windows idle segment failed one check: a missed tick (two network samples 2 s apart) is reconstructed by the backend as designed, and `compare_agent_trace.py`, the replay, and `live_report.py` counted that second as an extra point. They now count it as filled (no sample to compare with); `TraceReplayTests.MissedTick_IsFilledByTheReconstruction_NotCountedAsExtra`. The live report rebuilt from that run passes |

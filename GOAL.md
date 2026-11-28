# GOAL.md

Goal and progress tracker. Read this file first to learn what is done and what is next. Scope, protocol, and research definitions stay in `COURSEWORK_CONTEXT.md`. Design detail is in `ARCHITECTURE.md` and `TELEMETRY_PIPELINE.md`. Rules are in `AGENTS.md`.

## How to use this file (for AI tools and the team)

- Work on the first phase whose status is not `done`. Do not start a later phase until the developer confirms the gate of the current one.
- Tick a task (`[x]`) only after it is verified: code builds, relevant tests pass, and the check named in the task was run. Add one line of evidence in the Progress log.
- When a task changes scope, a contract, or a decision, update the detail documents too and record the decision in the Decisions log.
- Keep `Current focus` accurate. Update the phase `Status` line (`not started`, `in progress`, `done`).
- Do not invent tasks silently. Ask the developer before adding scope.
- Temporary shortcuts (open endpoints, dev seeds) are marked `TODO(phase N)` in code and listed under Temporary shortcuts below, so they cannot be forgotten.

## Goal

Deliver before the coursework defense a working cross-platform monitoring system with measured results:

1. An agent that collects CPU, RAM, disk, and network metrics, reduces telemetry at the source (error-bounded filter, anchors, Gorilla), and sends it to a backend.
2. A backend that authenticates agents, decodes and stores data in PostgreSQL + TimescaleDB, and serves it to a web UI.
3. A web UI for host status and metric charts, behind user authentication with roles.
4. Evidence for the research question in `COURSEWORK_CONTEXT.md` B1: traffic reduction X per metric type, always reported together with the error Y_max <= epsilon.

Priority order if time runs out: phases 1 to 3 are the coursework core (pipeline, storage, measured results). Phases 4 and 5 make it a usable system. Phase 6 is optional polish.

## Current focus

- Phase: 4 is done. Phase 3 is skipped on developer request (decision A34)
- Next task: 5.1 (user auth table, `PasswordHasher`, cookie scheme, antiforgery, login rate limit)
- Blockers: none. On the development Windows machine the legacy performance counters are damaged (`lodctr /R` as administrator fixes them); the e2e Windows runner is not affected

## Phase overview

| Phase | Name | Status | Gate to next phase |
|---|---|---|---|
| 1 | Minimal backend, mock data, two ingest variants, primary analysis | done | Tests pass, both endpoints store correct data, primary analysis recorded |
| 2 | Agent and agent authentication | done | Real agent enrolls, sends batches, data stored correctly |
| 3 | Secondary analysis on real agent data | not started (skipped for now, A34) | Final demo numbers recorded |
| 4 | Minimal frontend without user authentication | done | Host list and charts work against real data |
| 5 | User authentication, roles, enrollment and users screens | not started | Login, roles, and lockdown of open endpoints verified |
| 6 | Deployment and distribution (if time allows) | not started | Install and run from published artifacts |

---

## Phase 1. Minimal backend, mock data, two ingest variants, primary analysis

Status: done

Purpose: prove the pipeline and the storage with deterministic mock data before any real agent exists. If phases 2 to 4 run out of time, the primary analysis alone must be enough to present the research result.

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
- [x] 1.11 Dev host seeding, no authentication. Mark `TODO(phase 2)`.
- [x] 1.12 Backend tests: valid batch on both endpoints, invalid payload, truncated stream, unknown algorithm, duplicate batch ID, host mismatch, zero-series batch, raw and optimized reconstruction equal within epsilon.
- [x] 1.13 Verification run: build, all tests, feed the mock trace, check row counts, `payload_bytes`, and counters in the database.
- [x] 1.14 Primary analysis (outside the application, in `analytics/`): SQL for X per metric kind from `payload_bytes` and from streams only, Python notebook for Y_max, Y_norm, MAE, RMSE against the exported original traces, sweep over epsilon and filter (Swing, Deadband, none), flush interval comparison (10, 20, 30 s), plots, and a short written summary in the Results log.

Exit criteria:

- All unit and backend tests pass and the error bound holds for every reported configuration.
- Both endpoints store identical-quality data and the counters allow the X calculation by SQL.
- Primary analysis recorded in the Results log with X next to Y for each metric type.

---

## Phase 2. Agent and agent authentication

Status: done. Started on developer request before 1.14 was closed (decision A28). Start condition: the pipeline works and the API stores data correctly.

Tasks:

- [x] 2.1 Agent project skeleton: `Program.cs` modes `run` and `enroll`, `AgentOptions`, systemd and Windows Service hosting.
- [x] 2.2 Linux collectors behind `IMetricCollector`: CPU, RAM, network from `/proc`, disk via `DriveInfo`. Pure parsers with fixture tests (first tick, counter reset, wraparound, zero elapsed time).
- [x] 2.3 Windows collectors through PDH and memory API, behind the same interface. Parser or wrapper tests that need no Windows API.
- [x] 2.4 `SeriesPipeline` per metric (filter, anchor, Gorilla), `FilterFactory`, `BatchAssembler`. Reuse what phase 1 created.
- [x] 2.5 Transport: `BatchSender`, backoff with jitter, response handling (2xx, 400, 401, 429, 5xx). Reuse the phase 1 feeder code where possible. Idle heartbeat per decision A12: if no batch was sent for `T_max`, seal an empty batch at the next flush tick, with a test that covers a collector failure.
- [x] 2.6 Outbox: in-memory ring first, then SQLite outbox (should-have). Ordered replay after network loss.
- [x] 2.7 Backend: agent authentication. `AgentToken` scheme and handler, token cache, `SecretHasher`, host ID claim check against the envelope, revocation. Remove `TODO(phase 2)` open ingest.
- [x] 2.8 Backend: enrollment. Host creation and one-time code, `POST /api/agent/enroll`, hashed storage, code consumption in one transaction. Host creation without a UI follows decision A9.
- [x] 2.9 Agent: `enroll` command and credential stores (file mode 0600, DPAPI). Token never logged.
- [x] 2.10 Agent: optional local trace recording (raw 1 Hz samples to CSV) so phase 3 can compute Y on real data.
- [x] 2.11 Tests: backend agent authentication (valid, missing, revoked, wrong host, cross-channel misuse), enrollment (valid, used, expired, concurrent redeem).
- [x] 2.12 End to end on Linux: enroll an agent, run for at least one hour, check stored data, `payload_bytes`, and counters. Repeat a short run on Windows.

Exit criteria:

- A real agent enrolls with a one-time code and sends batches with its token, and unauthenticated or wrong-host ingest is rejected.
- Stored real data matches the agent's local trace within epsilon.
- No raw token or code appears in logs.

---

## Phase 3. Secondary analysis on real agent data

Status: not started. Start only after the phase 2 gate.

Tasks:

- [ ] 3.1 Define the experiment matrix: metrics, filters, epsilon values per metric, flush intervals, run duration, load profiles (idle, CPU load, network transfer, memory growth).
- [ ] 3.2 Run the agent on Linux (primary) and Windows (secondary) with trace recording on, long enough for each profile. Save the recorded traces in `analytics/results/traces`.
- [ ] 3.3 Offline replay: run every filter and epsilon over the recorded traces with the shared code to fill the configurations that were not run live.
- [ ] 3.4 SQL and notebook analysis for X, Y_max, Y_norm, MAE, RMSE per metric type. State whether HTTP headers are included (they are not).
- [ ] 3.5 Compare baseline levels 1 to 4 from `COURSEWORK_CONTEXT.md` B3 on the same traces (level 1 JSON only if its estimate is needed for the written work).
- [ ] 3.6 Compare with the working hypothesis in B1 and explain deviations.
- [ ] 3.7 Trade-off plots for the written work and the demo (epsilon versus X, per metric).
- [ ] 3.8 Record final figures in the Results log and freeze the demo configuration.

Exit criteria:

- Final numbers exist for every metric type, each X reported with its Y.
- The demo configuration (epsilon values, filter, flush interval) is fixed and recorded.

---

## Phase 4. Minimal frontend without user authentication

Status: done. Started on developer request without the phase 3 gate (decision A34).

Tasks:

- [x] 4.1 `Monitoring.Web` scaffold: Vite, React, TypeScript strict, MUI theme, ESLint, Vitest, Testing Library, `react-router`, `@mui/x-charts`.
- [x] 4.2 API client layer (same origin, error types) and DTO types matching `Monitoring.Shared/Contracts`.
- [x] 4.3 Backend: read endpoints `GET /api/hosts`, `GET /api/hosts/{id}`, latest values, metric series with `time_bucket` and `maxPoints`. Open for now, marked `TODO(phase 5)`.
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

## Phase 5. User authentication, roles, enrollment and users screens

Status: not started. Start only after the phase 4 gate. Agent authentication is already done in phase 2.

Tasks:

- [ ] 5.1 Backend: `app_user` table and migration, `PasswordHasher`, cookie scheme, antiforgery, login rate limit, `security_stamp` validation.
- [ ] 5.2 Backend: `AdminOnly` and `ViewerOrAdmin` policies applied to endpoint groups per the matrix in `ARCHITECTURE.md` section 3. Bootstrap Admin seeder.
- [ ] 5.3 Backend: lock down every endpoint marked `TODO(phase 5)` (host creation, enrollment codes, read endpoints, revoke, archive, unarchive, permanent delete).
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

## Phase 6. Deployment and distribution (if time allows)

Status: not started. Start only if phases 1 to 5 are done before the defense.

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
| A7 | Phase order: pipeline and storage with mock data, agent, real-data analysis, frontend, user auth, deployment | 2026-10-10 |
| A8 | Mock feeder is a `mock-feed` command in `Monitoring.Agent` that reuses `SeriesPipeline`, `BatchAssembler`, and `BatchSender`. No new project | 2026-10-10 |
| A9 | In phase 2 hosts and enrollment codes are created through a temporary open `POST /api/hosts` (development only), locked down in task 5.3 | 2026-10-10 |
| A10 | Agent is distributed through GitHub Releases with install scripts for Linux and Windows. winget and Scoop only if time remains. The server is published as a container image | 2026-10-10 |
| A11 | The baseline endpoint uses the same envelope as the optimized one with the raw-binary algorithm ID, so both are measured with identical framing. Level 2 by formula (16 bytes times N) stays available from `raw_point_count` | 2026-10-10 |
| A12 | Heartbeat: an empty batch (header only, zero series, 37 bytes) is sent only when no batch was sent for `T_max`. In normal operation anchors already produce data batches, so it covers a live agent whose collectors produce nothing. Host status is Online if any batch arrived within `T_max` + 2 flush intervals | 2026-10-10 |
| A14 | Round-in-range Swing knot values (the value with the fewest significant mantissa bits inside the allowed interval) are approved for phase 3 only, as a separate algorithm ID. The error guarantee is unchanged. Text restored from `TELEMETRY_PIPELINE.md` section 8 and the `implement-lossy-filter` skill | 2026-10-12 |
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
| A25 | `POST /api/hosts/{id}/enrollment-codes` and `POST /api/hosts/{id}/revoke` are open in Development like `POST /api/hosts` (A9), so revocation and re-enrollment can be exercised before phase 5. Locked down in task 5.3 | 2026-10-16 |
| A26 | A valid batch whose envelope host ID differs from the token's `host_id` claim gets 403 `host_mismatch`. The agent treats it like 401 | 2026-10-16 |
| A27 | The idle heartbeat counts from the last sealed batch, not the last sent one. Sealed batches leave in order, so the two agree once the outbox drains | 2026-10-16 |
| A28 | Phase 2 started on developer request while task 1.14 (primary analysis) is still open | 2026-10-16 |
| A29 | Analysis scripts in `analytics/` may use numpy, pandas, matplotlib, SQLAlchemy, and psycopg2 (`analytics/requirements.txt`). They are not application dependencies | 2026-10-16 |
| A30 | The analysis folder is `analytics/` (scripts and SQL in git, generated `analytics/results/` gitignored), not `research/`. `mock-feed --out` defaults to `analytics/results/traces` | 2026-10-16 |
| A31 | `docker-compose.test.yml` (project `monitoring-test`, own database) runs the backend in Development and an Ubuntu 24.04 agent that enrolls itself through the open host endpoint. There is no Windows container: the development machine runs Windows 11 Home with the Linux Docker engine, so the Windows agent is tested natively on the host | 2026-10-16 |
| A32 | End-to-end tests run on fresh GitHub-hosted runners (`.github/workflows/e2e.yml`), started by hand or by the `e2e` label on a pull request. Linux: tests, mock sweep with `report.py`, and the Ubuntu agent of `docker-compose.test.yml`. Windows: agent tests, then PostgreSQL 17 of the runner image with the official TimescaleDB 2.22.1 Windows build, the backend, and the Windows agent installed natively. Each real agent is checked against its trace by `tests/e2e/compare_agent_trace.py` | 2026-10-17 |
| A33 | Task 2.12 is accepted with 10 to 15 minute agent runs on the e2e runners (Linux and Windows) instead of one hour on Linux. Longer real-data runs belong to phase 3 | 2026-10-17 |
| A34 | Phase 3 is skipped on developer request and stays `not started`. Phase 4 starts without the phase 3 gate | 2026-11-27 |
| A35 | Phase 4 read endpoints (`GET /api/hosts`, `/api/hosts/{id}`, `/metrics/latest`, `/metrics/{kind}`) are anonymous and mapped only in Development, like A9. A compose backend needs `ASPNETCORE_ENVIRONMENT=Development` (set in `.env`) until phase 5. Host status is computed at read time with `Hosts:OnlineThresholdSeconds` (default 120) | 2026-11-27 |
| A36 | Phase 4 has a minimal Create host dialog on top of the development `POST /api/hosts`. It shows the enrollment code once. The full enrollment screen with revoke and archive stays in 5.6 | 2026-11-27 |
| A37 | Permanent host deletion is separate from reversible archive. In Development, any caller can delete a host of any status only by supplying its exact display name; the backend purges all dependent telemetry, enrollment codes, and credentials in one transaction. Typed confirmation is not authorization. Keep the route Development-only until task 5.3 applies Admin authorization | 2026-11-27 |

## Temporary shortcuts

Every item must be removed by the named phase. Removed in 2.7 and 2.8: unauthenticated ingest endpoints and dev host seeding.

| Shortcut | Added in | Remove in |
|---|---|---|
| Open host management (create, enrollment codes, revoke, archive, unarchive, and permanent delete), Development only (decisions A9, A25, A37) | 2.8/4.9 | 5.3 |
| Open read endpoints, Development only (decision A35) | 4.3 | 5.3 |

## Results log

Fill one row per analysis run. X is always reported next to Y.

| Date | Phase | Trace | Metric | Filter | Epsilon | X streams only | X full body | Y_max | Y_norm | Notes |
|---|---|---|---|---|---|---|---|---|---|---|
| | | | | | | | | | | |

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
| 2026-10-12 | 1.12 | Both endpoints covered as listed. Host ID mismatch between the envelope and the token cannot exist before agent authentication, so it stays with task 2.11. Phase 1 covers the unknown and the archived host |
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

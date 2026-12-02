# ARCHITECTURE.md

Application architecture detail. It extends `COURSEWORK_CONTEXT.md` (parts A3 to A6) and `AGENTS.md` and does not repeat them. Agent pipeline internals are in `TELEMETRY_PIPELINE.md`.

Status markers: unmarked statements are decided. "Proposed" items need developer approval before implementation.

Visual versions of these diagrams exist as published artifacts: "Server Monitoring Architecture", "Monitoring Database Design", "Source-Side Telemetry Pipeline".

## 1. Components

```text
Monitored host (xN)                 Central server (docker compose up)                 Operator
+---------------------+            +-------------------------------------+          +-------------+
| Agent               |  A1 enroll | Backend (ASP.NET Core Minimal API)  |    U1    | Browser     |
|  collectors         |----------->|  agent routes   AgentToken scheme   |<---------|  React SPA  |
|  pipeline (S0-S3)   |  A2 batch  |  user routes    Cookie scheme       | same     |  (MUI)      |
|  outbox (SQLite)    |----------->|  ingest / query / enrollment / users| origin   +-------------+
|  sender             |            |  static SPA files (wwwroot)         |
+---------------------+            +------------------+------------------+
                                                      | Npgsql (internal network)
                                   +------------------v------------------+
                                   | PostgreSQL + TimescaleDB            |
                                   |  schema app | schema telemetry      |
                                   +-------------------------------------+
```

- One backend process serves the SPA bundle and the JSON API from one origin. There is no CORS configuration.
- Agents only make outbound HTTPS calls. The database port is not published.
- Solution projects and dependency direction are defined in `AGENTS.md` section 4. `Monitoring.Web` is built by the Docker image build and copied into the backend `wwwroot`.

## 2. Authentication

Two channels, two authentication schemes. Endpoint groups name their scheme explicitly. No endpoint accepts both.

| Aspect | User channel (Web UI) | Agent channel |
|---|---|---|
| Scheme | Cookie | `AgentToken` (custom handler) |
| First credential | Username and password (`PasswordHasher<T>`, PBKDF2) | One-time enrollment code: 128-bit random, SHA-256 stored, expires after 30 minutes |
| Working credential | Encrypted auth ticket in an `HttpOnly; Secure; SameSite=Strict` cookie, 8 h sliding | Opaque token `mst_<credentialId>.<secret>`, 256-bit secret, SHA-256 stored |
| Sent as | Cookie, plus `X-XSRF-TOKEN` on POST, PATCH, DELETE | `Authorization: Bearer mst_...` |
| Claims | `sub`, `role`, `stamp` | `host_id`, `credential_id` |
| Revocation | Logout. Disabling a user or resetting a password rotates `security_stamp`, cookie re-validated every 5 min | Admin sets `revoked_at`, token cache entry evicted, next batch returns 401 |
| Abuse limits | Login rate limit per IP and per username | Enroll rate limit per IP (10 per minute, `Enrollment:RateLimitPerMinute`), batch body limit 1 MiB |

Decisions:
- The agent token is opaque, not a JWT. The backend is one process next to its database, so validation is an indexed hash lookup (cached 60 s) and revocation is immediate. If stateless validation is ever needed, add an exchange endpoint for a short-lived JWT without changing the agent otherwise.
- Hash comparison runs in fixed time. Tokens, codes, and passwords never appear in logs, exceptions, or URLs.
- The first Admin is created at startup from `BOOTSTRAP_ADMIN_USERNAME` and `BOOTSTRAP_ADMIN_PASSWORD`, only when `app.app_user` is empty. The last active Admin cannot be disabled or demoted. An Admin cannot disable themselves.
- Failed logins return one message for unknown user, disabled user, and wrong password.
- The SPA learns the current role from `GET /api/auth/me`. Role-aware UI only hides controls. The server enforces every policy.

## 3. Authorization matrix

Policies are attached to endpoint groups, so a new endpoint inherits its group rule. Paths are the planned contract. Changing them needs approval.

| Endpoint | Purpose | Anonymous | Agent | Viewer | Admin |
|---|---|---|---|---|---|
| `POST /api/auth/login` | Start session | yes | | | |
| `POST /api/auth/logout`, `GET /api/auth/me` | End session, current user | | | yes | yes |
| `GET /api/hosts`, `GET /api/hosts/{id}` | Host list and status | | | yes | yes |
| `GET /api/hosts/{id}/metrics/latest`, `GET /api/hosts/{id}/metrics/{kind}` | Current values, chart series | | | yes | yes |
| `POST /api/hosts` | Create host, return first enrollment code | | | | yes |
| `POST /api/hosts/{id}/enrollment-codes` | Issue a new code | | | | yes |
| `POST /api/hosts/{id}/revoke`, `POST /api/hosts/{id}/archive` | Revoke token, archive host | | | | yes |
| `DELETE /api/hosts/{id}` | Permanently delete a host and all its data; requires the exact display name | | | | yes |
| `GET/POST /api/users`, `PATCH /api/users/{id}` | Manage users | | | | yes |
| `POST /api/agent/enroll` | Redeem code for token | with valid code | | | |
| `POST /api/agent/batches` | Send telemetry | | own host only | | |
| `POST /api/agent/batches/raw` | Baseline telemetry: same envelope, raw-binary algorithm (decision A11) | | own host only | | |
| `GET /healthz` | Container health | yes | | | |

Until task 5.3, host creation, enrollment-code issuance, revoke, archive, unarchive, and permanent delete are mapped anonymously and only in the Development environment (decisions A9, A25, and A37 in `GOAL.md`). The read endpoints (`GET /api/hosts`, `GET /api/hosts/{id}`, `GET /api/hosts/{id}/metrics/...`) follow the same rule until 5.3 (decision A35). `GET /healthz` is always mapped. The typed-name confirmation prevents accidental deletion; it is not authorization, and callers with access to the Development API can invoke the endpoint directly.

Series query: `GET /api/hosts/{id}/metrics/{kind}?instance=&from=&to=&maxPoints=`. Defaults: empty instance, `to` = now, `from` = `to` - 1 h, `maxPoints` 500 (1 to 2000). The period is at most 31 days. Invalid values give 400 `invalid_request`, an unknown host or series gives 404. Online status uses the setting `Hosts:OnlineThresholdSeconds` (default 120), because the backend does not know the agent flush interval.

## 4. Flows

### 4.1 User sign-in and a role-checked request

1. SPA calls `GET /api/auth/me`. It receives 401 and shows the login screen.
2. SPA posts credentials to `POST /api/auth/login`. The backend verifies the hash, checks `is_disabled`, and sets the session cookie and an antiforgery cookie.
3. SPA calls `GET /api/auth/me` and receives id, username, and role.
4. A state-changing call carries the cookie and `X-XSRF-TOKEN`. The backend checks the ticket, the antiforgery token, and the policy. Viewer on an Admin route gets 403.

### 4.2 Agent enrollment

1. Admin creates a host in the UI. The backend inserts `host` (status `Pending`) and `enrollment_code` (hash, expiry now + 30 min) and returns the plain code once.
2. UI shows the command `agent enroll --server <URL> --code <CODE>`. The Admin runs it on the target host.
3. Agent posts the code to `POST /api/agent/enroll` with hostname, OS, and agent version.
4. Backend locks the code row (`FOR UPDATE`). If it exists, is unused, is not expired, and its host is not archived, the backend marks it used, revokes an earlier active credential of the host, creates `agent_credential` with the secret hash, sets the host `Active` with the reported hostname, OS, and agent version, and returns host ID and token with `Cache-Control: no-store`. Otherwise it returns 400 `enrollment_code_invalid`.
5. Agent stores the token (file mode 0600 on Linux, DPAPI machine scope on Windows) and starts sampling.

One host has at most one active credential (partial unique index).

### 4.3 Batch ingest

1. Agent seals a batch every flush interval, writes it to the outbox, and posts it with the bearer token.
2. Backend resolves the credential (cache, then database), compares the hash, and checks `revoked_at`. Any failure returns 401.
3. Backend validates magic, version, algorithm, and size, then checks that the envelope host ID equals the `host_id` claim. A mismatch returns 403 `host_mismatch` (decision A26).
4. In one transaction (run again when PostgreSQL aborts it with a deadlock or a serialization failure, decision A42): insert `ingest_batch` with `ON CONFLICT (host_id, batch_uid) DO NOTHING`. Zero rows means a duplicate: commit, return 200, write nothing else.
5. For a new batch: decode each series stream, join the first knot to the stored last knot of the series, reconstruct the 1 Hz grid, bulk-insert samples, insert `batch_series` counters, update the last knot and `host.last_seen_at`, commit, return 202. Knots are not joined across a run-start marker or when they are more than `T_max` apart (`TELEMETRY_PIPELINE.md` section 3).
6. Agent deletes the batch from the outbox on 2xx. 400 goes to dead-letter. 401 stops sending until re-enrollment. 429, 5xx, and timeouts retry with exponential backoff and jitter. One batch is in flight at a time, oldest first.

### 4.4 Viewing hosts and charts

- Host list polls `GET /api/hosts` every 15 s while the tab is visible. Status is derived on read: `Online` if any batch (data or idle heartbeat) arrived within `T_max` plus 2 flush intervals (120 s at a 30 s flush), `Offline` otherwise. `Pending`, `Revoked`, and `Archived` come from `host.status`.
- Anchors guarantee a knot per series at least every `T_max`, so data batches arrive regularly even for flat signals. If no batch was sent for `T_max` (for example when collectors produce nothing), the agent sends an empty idle heartbeat batch. The backend accepts a batch with zero series and only updates `last_seen_at`.
- Chart queries use `time_bucket` with `avg(value)` and a whole-second width of `(to - from) / (maxPoints / 2)`, so the UI never receives more than `maxPoints` points, including breaks. A gap between buckets longer than the width plus 90 s (`T_max` plus a 30 s flush) is returned as a point with a null value, which the chart draws as a break.
- Polling only. No WebSockets.

### 4.5 Revocation and re-enrollment

Admin revokes: the backend sets `revoked_at`, sets host status `Revoked`, and evicts the cache entry. The next agent request returns 401 and the agent stops, keeping its outbox. The Admin issues a new code for the same host ID and flow 4.2 repeats, so history stays attached and queued batches are still accepted.

### 4.6 Permanent host deletion

`DELETE /api/hosts/{id}` requires a JSON body with `confirmationName` exactly matching the host's displayed name. The backend locks the host row, verifies the name, and in one transaction deletes its metric samples, per-batch series counters, batches, metric series, enrollment codes, credentials, and host row in foreign-key-safe order. Credential cache entries are evicted after commit. This works for every host status and is irreversible; use archive when history must be preserved. Deleting a host invalidates its agent credentials, so the agent can no longer upload to that host.

The current host-management API is anonymous in Development only. Exact-name confirmation is a guard against mistakes, not a security boundary; task 5.3 must apply the Admin policy before these endpoints are exposed outside Development.

## 5. Data model

Decision: one database, two schemas. Rationale: the ingest write (batch row, samples, series last knot, host `last_seen_at`) must be one transaction for idempotency, and foreign keys from telemetry to hosts must be real. A second database would lose both. A single schema gives no boundary. Two schemas keep a visible boundary, per-schema grants, and a cheap path to split later (drop two foreign keys, move one schema). A separate time-series engine is out of scope because the stack is fixed and research queries join batch counters with host metadata in SQL.

```mermaid
erDiagram
  app_user ||--o{ host : "created_by"
  app_user |o--o{ agent_credential : "revoked_by"
  app_user ||--o{ enrollment_code : "created_by"
  host ||--o{ enrollment_code : "host_id"
  host ||--o{ agent_credential : "host_id"
  host ||--o{ metric_series : "host_id"
  host ||--o{ ingest_batch : "host_id"
  metric_kind ||--o{ metric_series : "metric_kind_id"
  codec_algorithm ||--o{ ingest_batch : "algorithm_id"
  metric_series ||--o{ metric_sample : "series_id"
  metric_series ||--o{ batch_series : "series_id"
  ingest_batch ||--o{ batch_series : "batch_id"
  app_user {
    uuid id PK
    citext username UK
    text password_hash
    text role
    boolean is_disabled
    uuid security_stamp
    timestamptz created_at
    timestamptz last_login_at "nullable"
  }
  host {
    uuid id PK
    text display_name
    text hostname "nullable"
    text os_family "nullable"
    text os_version "nullable"
    text agent_version "nullable"
    text status
    uuid created_by FK
    timestamptz created_at
    timestamptz enrolled_at "nullable"
    timestamptz last_seen_at "nullable"
  }
  enrollment_code {
    uuid id PK
    uuid host_id FK
    bytea code_hash UK
    timestamptz expires_at
    timestamptz used_at "nullable"
    uuid created_by FK
    timestamptz created_at
  }
  agent_credential {
    uuid id PK
    uuid host_id FK
    bytea secret_hash
    timestamptz created_at
    timestamptz last_used_at "nullable"
    timestamptz revoked_at "nullable"
    uuid revoked_by FK "nullable"
  }
  metric_series {
    int id PK
    uuid host_id FK
    smallint metric_kind_id FK
    text instance
    timestamptz last_knot_ts "nullable"
    float8 last_knot_value "nullable"
    timestamptz created_at
  }
  metric_kind {
    smallint id PK
    text code UK
    text unit
    text description "nullable"
  }
  ingest_batch {
    bigint id PK
    uuid host_id FK
    uuid batch_uid UK
    smallint protocol_version
    smallint algorithm_id FK
    int payload_bytes
    timestamptz first_ts "nullable"
    timestamptz last_ts "nullable"
    timestamptz received_at
  }
  codec_algorithm {
    smallint id PK
    text code UK
    text reconstruction
  }
  metric_sample {
    int series_id PK, FK
    timestamptz ts PK
    float8 value
    smallint kind
  }
  batch_series {
    int series_id PK, FK
    bigint batch_id PK, FK
    float8 epsilon
    int raw_point_count
    int knot_count
    int anchor_count
    int encoded_bytes
  }
```

Design points:
- `metric_sample` is narrow: `(series_id, ts, value, kind)`, primary key `(series_id, ts)`, hypertable with 1-day chunks, compression segmented by `series_id`. `kind` is 0 interpolated, 1 knot, 2 anchor. Which values are written is defined in `TELEMETRY_PIPELINE.md` section 6.
- The backend stores the reconstructed 1 Hz series. Each series keeps `last_knot_ts` and `last_knot_value` to join knots across batches.
- Epsilon and counters live in `batch_series` (batch by series) because epsilon has the unit of its metric. `raw_point_count` is N for baseline level 2. `encoded_bytes` is the Gorilla stream length.
- `ingest_batch.payload_bytes` is the HTTP body length (B_wire).
- `UNIQUE (host_id, batch_uid)` is the idempotency key. `metric_series` is unique on `(host_id, metric_kind_id, instance)`.
- Users are a small `app_user` table with a checked `role` column and `security_stamp`. Full ASP.NET Core Identity tables are not used.
- Foreign keys use RESTRICT. Archive preserves the host and experiment data; the explicit permanent-delete operation removes dependent telemetry and credentials transactionally.
- `metric_kind` and `codec_algorithm` are lookup tables seeded by migrations. `codec_algorithm.id` equals the envelope algorithm ID.
- Chunks older than 7 days are compressed by a compression policy.
- `host.created_by`, `enrollment_code.created_by`, and `agent_credential.revoked_by` reference `app_user`. Until `app_user` exists (task 5.1) the earlier migrations omit these columns, and the `app_user` migration adds them.
- Column lists in the diagram are the planned shape. The migrations are the source of truth once they exist.

## 6. Configuration and secrets

- Backend settings come from environment variables. Compose provides `ConnectionStrings__Default`, `BOOTSTRAP_ADMIN_USERNAME`, `BOOTSTRAP_ADMIN_PASSWORD`. A backend run on the host (development) takes `ConnectionStrings:Default` from `dotnet user-secrets`, never from `appsettings*.json`.
- The EF Core migration history table is `app.__ef_migrations_history`, so `public` stays empty.
- ASP.NET Core Data Protection keys are persisted to a volume so restarts keep sessions.
- Agent settings (`Agent` section): `ServerUrl` (overrides the URL stored at enrollment), `StateDirectory`, `FlushSeconds` (10 to 30), `Filter` (swing, deadband, gorilla, or raw: 16-byte points to `POST /api/agent/batches/raw`, baseline level 2 for the live traffic run, decision A38), `Epsilon` per metric, `Outbox` (sqlite or memory), `OutboxCapacity`, and the optional `TraceDirectory` for raw trace recording. Token and outbox live in the agent state directory, never in `appsettings*.json`: `credential.json` (mode 0600, directory 0700) on Linux or `credential.dat` (DPAPI, machine scope) on Windows, and `outbox.db`.
- TLS is required beyond a local demo, because the bearer token and the session cookie are credentials.

## 7. Deployment

| Unit | Form | State |
|---|---|---|
| `db` | TimescaleDB on PostgreSQL, pinned image tag, port not published, `pg_isready` health check. For development, `docker-compose.dev.yml` publishes `127.0.0.1:5432` (backend on the host, DataGrip) | volume `pgdata` |
| `backend` | Multi-stage image: Node builds `Monitoring.Web`, .NET SDK publishes `Monitoring.Backend`, ASP.NET runtime serves both. Applies migrations at startup and creates the bootstrap Admin | volume for Data Protection keys |
| `demo-agent` | Optional Linux agent container, compose profile `demo` | volume for token and outbox |
| Test stack | `docker-compose.test.yml` over `docker-compose.yml`, project `monitoring-test`: own database, backend in Development, Ubuntu 24.04 agent that enrolls itself on first start (`docker/`) | volumes `pgdata` and `agent-ubuntu-state` of that project |
| End-to-end CI | `.github/workflows/e2e.yml` on GitHub-hosted `ubuntu-24.04` and `windows-2025` runners, created and destroyed per run (decision A32) | artifacts of the run |
| Live research run | `.github/workflows/live.yml`: a chain of segments of up to about 5 h per OS (a hosted job lasts at most 6 h), each a fresh runner with the database, the backend, a raw and a swing agent side by side, and `tests/e2e/load_profile.py` (decision A41) | artifacts per segment and the `live-report` artifact |
| Agent on Linux | Self-contained publish, systemd unit, dedicated non-root user | `/var/lib/monitoring-agent` |
| Agent on Windows | Self-contained publish, Windows Service | `%ProgramData%\MonitoringAgent`, token protected with DPAPI |

## 8. Non-goals

Per `AGENTS.md`: no microservices, no message broker, no gateway, no analytics screens, no research calculations in the application.

## 9. Approval status

Approved by the developer (part of the decided design):

| Item | Where |
|---|---|
| Frontend dependencies `react-router`, `@mui/x-charts`, Vitest, Testing Library | `Monitoring.Web` |
| Admin users screen and `/api/users` endpoints | Frontend, backend |
| EF Core with Npgsql for the `app` schema and migrations, raw Npgsql binary `COPY` for samples | Backend |
| `PasswordHasher<T>` from `Microsoft.Extensions.Identity.Core` | Backend |
| Endpoint paths in section 3 | Public API contract |
| Per-series envelope sections | `TELEMETRY_PIPELINE.md` section 6 |
| Idle heartbeat batch (decision A12 in `GOAL.md`) | `TELEMETRY_PIPELINE.md` section 6 |
| `Microsoft.AspNetCore.Mvc.Testing` for backend endpoint tests | `Monitoring.Tests.Unit` |
| `Testcontainers.PostgreSql`: a TimescaleDB container per test run for backend tests (decision A15) | `Monitoring.Tests.Unit` |
| Folder layout in section 10 | All projects |

Nothing is pending approval at the moment.

## 10. Source layout

`★` marks files that exist as .NET templates. Everything else is created when its feature is implemented.

```text
src/
  Monitoring.Shared/
    Metrics/          MetricPoint, MetricKind
    Bits/             BitWriter, BitReader (ref struct)
    Gorilla/          GorillaEncoderState, GorillaEncoder, GorillaDecoder
    Filters/          ILossyFilter, SwingFilter, DeadbandFilter, PassThroughFilter, AnchorPolicy
    Reconstruction/   SignalReconstructor (linear for Swing, step-hold for Deadband)
    Protocol/         ProtocolConstants, AlgorithmId, BatchHeader, SeriesSection, BatchEnvelopeWriter, BatchEnvelopeReader, EnvelopeError, RawPointCodec
    Contracts/        HTTP DTOs: Auth, Host, Enrollment, Metric
  Monitoring.Agent/
    Program.cs, Worker.cs, AgentOptions.cs, appsettings*.json   run and enroll modes, 1 Hz loop, flush timer
    Collectors/       IMetricCollector, CollectorFactory, DiskCollector, MetricMath, Linux/ (ProcFile, ProcParsers, collectors), Windows/ (PdhQuery, collectors)
    Pipeline/         SeriesPipeline, FilterFactory, BatchAssembler, RawBatchAssembler, AgentPipeline, TraceRecorder
    Outbox/           IOutbox, SqliteOutbox, InMemoryOutbox
    Transport/        BatchSender, BackoffPolicy, OutboxSender, EnrollmentClient
    Mock/             MockTraceGenerator (profiles mixed, idle, load), TraceExporter, MockFeedCommand (decision A8), TraceReader, TraceReplay, ReplayCommand (offline replay, decision A39)
    Credentials/      AgentCredential, ICredentialStore, FileCredentialStore (0600), DpapiCredentialStore
    Cli/              EnrollCommand
  Monitoring.Backend/
    Program.cs        composition root: schemes, policies, routes, migrations
    Endpoints/        Auth, Host, Metric, User, Agent (enroll, batches), Health
    Auth/             AuthPolicies (scheme and policy registration), AgentTokenAuthenticationHandler, AgentTokenCache, TokenFormat, SecretHasher, BootstrapAdminSeeder
    Enrollment/       EnrollmentService
    Ingest/           IngestService, BatchValidator, SampleWriter, ParsedBatch
    Hosts/            HostService, HostStatusCalculator
    Metrics/          MetricQueryService
    Users/            UserService
    Data/             MonitoringDbContext, Entities/, Configurations/, Migrations/
    wwwroot/          built SPA, generated by the image build, not committed
  Monitoring.Web/
    src/api/          single API client layer: client, errors, types, auth, hosts, metrics, users
    src/auth/         AuthContext, RequireAuth, RequireAdmin
    src/pages/        Login, HostList, HostDetail, EnrollHost, Users, NotFound
    src/components/   AppShell, StatusChip, CurrentValueCard, MetricChart, TimeRangeSelect, EnrollmentCodeDialog, ConfirmDialog, states/
    src/hooks/        usePolling, useHosts, useHostMetrics
    src/utils/        format, time
tests/
  Monitoring.Tests.Unit/   Bits, Gorilla, Filters, Reconstruction, Protocol, Agent, Backend
```

Root files: `Dockerfile`, `docker-compose.yml`, `docker-compose.dev.yml`, `.env.example`, `analytics/` (analysis scripts and evaluation SQL; the generated `analytics/results/` with traces, tables, and plots stays outside git; `analytics/datasets/` holds the dataset manifests and live traces, the month traces themselves are gitignored).

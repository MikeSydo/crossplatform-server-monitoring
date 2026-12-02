# Architecture

How the monitoring system is built today: its parts, how an agent proves who it is, which endpoints exist, how
data moves, what the database stores, and how it all runs. It describes the current state; what is not built yet is
listed in section 8. How the agent reduces its traffic is in `TELEMETRY_PIPELINE.md`.

## 1. The parts and how they talk

```text
Monitored host (any number)          Central server (docker compose up)              Operator
+----------------------+            +-----------------------------------+           +-------------+
| Agent                |  enroll    | Backend (ASP.NET Core Minimal API)|  same     | Browser     |
|  collectors          |----------->|  agent routes: AgentToken scheme  |  origin   |  React SPA  |
|  pipeline            |  batches   |  host and metric routes (open,    |<----------|  (MUI)      |
|  outbox              |----------->|    Development only)              |           +-------------+
|  sender              |            |  serves the SPA files (wwwroot)   |
+----------------------+            +----------------+------------------+
                                                     | Npgsql, internal network
                                    +----------------v------------------+
                                    | PostgreSQL + TimescaleDB          |
                                    |  schema app  |  schema telemetry  |
                                    +-----------------------------------+
```

- **Agent**: a .NET Worker Service on each monitored host (Linux or Windows). Once per second it reads CPU, memory,
  disk, and network, reduces the data (`TELEMETRY_PIPELINE.md`), and sends one HTTP request every flush interval.
  It only makes outbound calls.
- **Backend**: one ASP.NET Core process. It accepts agent batches, stores them, answers the web UI, and serves the
  built SPA from the same origin, so there is no CORS configuration. It applies the database migrations at startup.
- **Web UI**: a React + TypeScript + MUI single-page app. It talks only to the backend API.
- **Database**: one PostgreSQL database with the TimescaleDB extension and two schemas, `app` and `telemetry`
  (section 5). Its port is not published outside the compose network.

The solution has five projects: `Monitoring.Agent`, `Monitoring.Backend`, `Monitoring.Shared` (the code both sides
must agree on: protocol, codecs, filters, reconstruction, DTOs), `Monitoring.Web`, and `Monitoring.Tests.Unit`.
The agent and the backend both reference `Monitoring.Shared` and never each other.

## 2. How an agent proves who it is

Only the agent channel has authentication today. User sign-in does not exist yet (section 8).

**Enrollment.** Someone creates a host and gets a one-time enrollment code. The agent exchanges that code for its
own long-lived token. From then on it sends the token with every batch.

| Aspect | Agent channel |
|---|---|
| Scheme | `AgentToken`, a custom authentication handler |
| First credential | A one-time enrollment code: 128-bit random, valid for 30 minutes, stored only as a SHA-256 hash |
| Working credential | An opaque token `mst_<credentialId>.<secret>` with a 256-bit secret, stored only as a SHA-256 hash |
| Sent as | `Authorization: Bearer mst_...` |
| Claims | `host_id`, `credential_id` |
| Revocation | Revoking a host sets `revoked_at` and evicts the cached entry; the next batch gets 401 |
| Abuse limits | Enrollment: 10 requests per minute per IP (`Enrollment:RateLimitPerMinute`). Batch body: at most 1 MiB |

Why it works this way:
- **An opaque token, not a JWT.** The backend sits next to its database, so checking a token is one indexed lookup
  by credential ID, cached for 60 s, and revocation takes effect at once.
- **Nothing secret is stored or shown in plain text.** Codes and secrets are stored only as hashes, compared in
  fixed time, and never written to logs, exceptions, or URLs. Enrollment responses carry `Cache-Control: no-store`.
- **Each endpoint group names its own policy.** There is no default scheme, so an agent token never opens a
  non-agent route by accident.

## 3. Endpoints

| Endpoint | Purpose | Who can call it |
|---|---|---|
| `POST /api/agent/enroll` | Exchange an enrollment code for an agent token | anyone with a valid code (rate-limited) |
| `POST /api/agent/batches` | Send telemetry (Swing, Deadband, or Gorilla batches) | an agent, for its own host only |
| `POST /api/agent/batches/raw` | Send raw-binary telemetry (16 bytes per point, the baseline of the traffic analysis) | an agent, for its own host only |
| `GET /healthz` | Container health check | anyone |
| `POST /api/hosts` | Create a host and return its first enrollment code | anyone, Development only |
| `POST /api/hosts/{id}/enrollment-codes` | Issue a new enrollment code | anyone, Development only |
| `POST /api/hosts/{id}/revoke` | Revoke the host's token | anyone, Development only |
| `POST /api/hosts/{id}/archive`, `POST /api/hosts/{id}/unarchive` | Hide a host and its data from the list, or bring it back | anyone, Development only |
| `DELETE /api/hosts/{id}` | Permanently delete a host and all its data; the body must carry the exact display name | anyone, Development only |
| `GET /api/hosts`, `GET /api/hosts/{id}` | Host list and one host with its status (`?archived=` / `?includeArchived=` for archived hosts) | anyone, Development only |
| `GET /api/hosts/{id}/metrics/latest` | Current value of every metric | anyone, Development only |
| `GET /api/hosts/{id}/metrics/{kind}` | One metric as a chart series | anyone, Development only |

**The host and metric endpoints are open on purpose and exist only in the Development environment.** They let the
system be used and tested before user sign-in exists. In Production they are not mapped at all, so a compose
backend needs `ASPNETCORE_ENVIRONMENT=Development` to show data. The typed-name check on delete prevents mistakes;
it is not a security boundary. In Development the backend also serves Swagger UI.

**Chart series query:** `GET /api/hosts/{id}/metrics/{kind}?instance=&from=&to=&maxPoints=`.
- Defaults: empty instance, `to` = now, `from` = `to` minus 1 hour, `maxPoints` 500 (allowed 1 to 2000). The
  period is at most 31 days.
- Invalid values give 400 `invalid_request`; an unknown host or series gives 404.

## 4. How data moves

### 4.1 Viewing hosts and charts

- The host list and the host page poll the backend every 15 s.
- A host's status is computed when it is read. `Online` means an active host whose last batch (data or idle
  heartbeat) arrived within `Hosts:OnlineThresholdSeconds` (default 120 s). Otherwise it is `Offline`. `Pending`,
  `Revoked`, and `Archived` come from the host row. The threshold is a setting because the backend does not know
  each agent's flush interval; 120 s covers the 60 s anchor plus two 30 s flushes.
- Anchors (`TELEMETRY_PIPELINE.md` section 4) give every metric at least one knot per minute, so batches keep coming
  even for a flat signal. If the collectors produce nothing for 60 s, the agent sends an empty heartbeat batch,
  which only updates `last_seen_at`.
- Charts are bucketed in the database with `time_bucket` and `avg(value)`. The bucket width is a whole number of
  seconds, `(to - from) / (maxPoints / 2)`, so the UI never receives more than `maxPoints` points. A pause between
  buckets longer than the width plus 90 s is returned as a point with a null value, and the chart draws a break.
- Only polling, no WebSockets.

### 4.2 Enrolling an agent

1. A host is created through `POST /api/hosts` (the web UI's Create host dialog calls it). The backend inserts the
   host with status `Pending` and an enrollment code (hash, expiry in 30 minutes) and returns the plain code once.
2. The operator runs `agent enroll --server <URL> --code <CODE>` on the target machine.
3. The agent posts the code to `POST /api/agent/enroll` with its hostname, OS, and agent version.
4. The backend locks the code row (`FOR UPDATE`). If the code exists, is unused, has not expired, and its host is
   not archived, the backend marks the code used, revokes any earlier active token of the host, stores the new
   token's hash, marks the host `Active` with the reported hostname, OS, and version, and returns the host ID and the
   token. Otherwise it returns 400 `enrollment_code_invalid`.
5. The agent stores the token in its state directory (a file with mode 0600 on Linux, DPAPI with machine scope on
   Windows) and starts sampling.

A host has at most one active token, enforced by a partial unique index.

### 4.3 Receiving a batch

1. The agent seals a batch every flush interval, puts it in its outbox, and posts it with its token.
2. The backend finds the token's credential (cache first, then database), compares the hash, and checks that it
   is not revoked. Any failure gives 401.
3. The backend checks the batch: magic bytes, protocol version, algorithm, and size. The host ID inside the batch
   must equal the token's host; otherwise the answer is 403 `host_mismatch`.
4. Everything is written in one transaction. The `ingest_batch` row goes in first with
   `ON CONFLICT (host_id, batch_uid) DO NOTHING`; if nothing was inserted, the batch is a duplicate, and the backend
   commits and returns 200 without writing anything else.
5. For a new batch the backend decodes each metric's stream, joins its first knot to the last stored knot of that
   metric, redraws every second between knots (`TELEMETRY_PIPELINE.md` section 8), bulk-inserts the samples with
   binary `COPY`, stores the per-metric counters, updates the last knot and `host.last_seen_at`, commits, and
   returns 202.
6. If PostgreSQL aborts the transaction with a deadlock or a serialization failure (two agents writing the same
   new TimescaleDB chunk at once), the backend runs the whole transaction again, up to four times with a short
   random pause. This is safe because a rolled-back transaction leaves nothing behind and a batch ID is stored once.
7. The agent removes the batch from its outbox on 2xx, moves it to the dead letters on 400, stops sending on 401 or
   403 until it is enrolled again, and retries with backoff on 429, 5xx, or a timeout. One batch is in flight at a
   time, oldest first.

### 4.4 Archiving a host

Archiving revokes the host's active token and sets its status to `Archived`. The host and all its data stay in
the database, but the host is left out of the host list (the UI has a separate Archived page), it cannot be
enrolled, and batches for it are rejected. Unarchiving brings the host back as `Revoked` if an agent was ever
enrolled, or `Pending` if not; its agent then needs a new enrollment code (flow 4.2).

### 4.5 Revoking and re-enrolling

Revoking sets `revoked_at` on the host's token, sets the host to `Revoked`, and evicts the cached credential. The
agent's next request gets 401, and the agent stops sending but keeps its outbox. A new enrollment code for the same
host repeats flow 4.2, so the history stays attached to the host and the queued batches are accepted afterwards.

### 4.6 Deleting a host permanently

`DELETE /api/hosts/{id}` takes a JSON body with `confirmationName` equal to the host's display name. The backend
locks the host row, checks the name, and in one transaction deletes the host's samples, per-batch counters,
batches, metric series, enrollment codes, tokens, and the host row, in an order that respects the foreign keys.
Cached credentials are evicted after the commit. This works for any status and cannot be undone; archive the host
instead when its history must be kept. The agent of a deleted host can no longer send data.

## 5. What the database stores

**One database, two schemas.** Storing a batch (batch row, samples, the metric's last knot, the host's
`last_seen_at`) must be one transaction so that a batch is stored exactly once, and the telemetry tables need real
foreign keys to the hosts. Two databases would lose both. Two schemas keep a visible boundary between application
data (`app`) and measurements (`telemetry`).

```mermaid
erDiagram
  host ||--o{ enrollment_code : "host_id"
  host ||--o{ agent_credential : "host_id"
  host ||--o{ metric_series : "host_id"
  host ||--o{ ingest_batch : "host_id"
  metric_kind ||--o{ metric_series : "metric_kind_id"
  codec_algorithm ||--o{ ingest_batch : "algorithm_id"
  metric_series ||--o{ metric_sample : "series_id"
  metric_series ||--o{ batch_series : "series_id"
  ingest_batch ||--o{ batch_series : "batch_id"
  host {
    uuid id PK
    text display_name
    text hostname "nullable"
    text os_family "nullable"
    text os_version "nullable"
    text agent_version "nullable"
    text status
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
    timestamptz created_at
  }
  agent_credential {
    uuid id PK
    uuid host_id FK
    bytea secret_hash
    timestamptz created_at
    timestamptz last_used_at "nullable"
    timestamptz revoked_at "nullable"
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

- **`app` schema:** `host`, `enrollment_code`, `agent_credential`. A host has the status `Pending`, `Active`,
  `Revoked`, or `Archived`.
- **`telemetry` schema:** the metric series of each host, the samples, the received batches, and their per-metric
  counters, plus two lookup tables seeded by the migrations: `metric_kind` (the five metrics) and `codec_algorithm`
  (raw, swing, deadband, gorilla; its ID equals the algorithm ID in a batch).
- **`metric_sample`** is narrow, `(series_id, ts, value, kind)`, with the primary key `(series_id, ts)`. It is a
  TimescaleDB hypertable with 1-day chunks, compressed by `series_id`; chunks older than 7 days are compressed by a
  policy. `kind` is 1 for a point the agent sent (a knot) and 0 for a point the backend redrew between knots. The
  value 2 (anchor) is defined but not written, because a batch carries only the number of anchors.
- **The backend stores the full redrawn series at one point per second**, whatever the algorithm. That is why the
  traffic analysis compares the bytes on the wire and not the size of the database. Each series keeps
  `last_knot_ts` and `last_knot_value` to join knots across batches.
- **`batch_series`** holds the epsilon and the counters per batch and metric: `raw_point_count` (points measured),
  `knot_count`, `anchor_count`, and `encoded_bytes` (the Gorilla stream length). `ingest_batch.payload_bytes` is the
  length of the HTTP body. These two tables are what the traffic analysis reads.
- **Uniqueness:** `(host_id, batch_uid)` on `ingest_batch` makes a batch idempotent; `(host_id, metric_kind_id,
  instance)` on `metric_series`.
- **Foreign keys use RESTRICT.** Archiving keeps everything; only the explicit permanent delete removes a host's
  data, in one transaction.
- Schema changes go through versioned EF Core migrations; TimescaleDB statements are raw SQL inside them. The
  migration history table is `app.__ef_migrations_history`, so the `public` schema stays empty.

## 6. Configuration and secrets

**Backend.** Settings come from environment variables. Compose sets `ConnectionStrings__Default` from the
`POSTGRES_*` values in `.env` and `ASPNETCORE_ENVIRONMENT` (Production unless `.env` says otherwise). A backend run
directly on the development machine takes `ConnectionStrings:Default` from `dotnet user-secrets`, never from
`appsettings*.json`. Other settings: `Enrollment:RateLimitPerMinute` (default 10) and
`Hosts:OnlineThresholdSeconds` (default 120).

**Agent.** The `Agent` section of `appsettings.json`, environment variables, or `run --Agent:...` arguments:

| Setting | Meaning | Default |
|---|---|---|
| `ServerUrl` | Overrides the server URL stored at enrollment | the enrolled URL |
| `StateDirectory` | Where the token, the outbox, and by default the traces live | `/var/lib/monitoring-agent` on Linux, `%ProgramData%\MonitoringAgent` on Windows |
| `FlushSeconds` | How often a batch is sealed, 10 to 30 | 30 |
| `Filter` | `swing`, `deadband`, `gorilla` (no lossy filter), or `raw` (16-byte points to `POST /api/agent/batches/raw`, the baseline of the traffic analysis) | `swing` |
| `Epsilon` | Error bound per metric: `Cpu`, `Mem`, `Disk` in percentage points, `Net` in bytes per second | 0.5, 0.1, 0.05, 1000 |
| `Outbox` | `sqlite` (survives restarts) or `memory` | `sqlite` |
| `OutboxCapacity` | Most batches kept while the backend is unreachable | 20000 (about a week at 30 s) |
| `TraceDirectory` | When set, every measured point is also written to a CSV trace | off |

The token never appears in a settings file: it is stored in the state directory as `credential.json` (mode 0600,
directory 0700) on Linux or `credential.dat` (DPAPI, machine scope) on Windows. The outbox is `outbox.db` next to it.

**TLS.** Compose publishes the backend over plain HTTP on `127.0.0.1:8080` for local use. Beyond a local demo it
must sit behind TLS, because the agent token is a credential.

## 7. How it runs

| Unit | What it is | Where its data lives |
|---|---|---|
| `db` (`docker-compose.yml`) | TimescaleDB 2.22.1 on PostgreSQL 17, pinned tag, `pg_isready` health check, port not published | volume `pgdata` |
| `backend` (`docker-compose.yml`) | A multi-stage image: Node builds `Monitoring.Web`, the .NET SDK publishes `Monitoring.Backend`, and the ASP.NET runtime serves both. Published on `127.0.0.1:8080` | the database |
| Development overlay | `docker-compose.dev.yml` publishes the database on `127.0.0.1:5432`, for a backend run on the host and for DataGrip | volume `pgdata` |
| Test stack | `docker-compose.test.yml` over the other two, project `monitoring-test`: its own database, the backend in Development on `127.0.0.1:5103`, and an Ubuntu 24.04 agent container that enrolls itself on first start (`docker/`) | volumes of that project |
| `e2e` workflow | `.github/workflows/e2e.yml` on fresh GitHub-hosted `ubuntu-24.04` and `windows-2025` runners: tests, the mock analysis, and a real agent on each OS checked against its own trace | run artifacts |
| `live` workflow | `.github/workflows/live.yml`: the traffic analysis on real servers, a chain of segments of up to about 5 hours per OS, each on a fresh runner with the database, the backend, a raw and a swing agent side by side, and a load generator | run artifacts, then `Result_Log.md` |
| Agent | A .NET Worker Service started with `run`. It supports running under systemd on Linux and as a Windows Service; there are no installer scripts yet | its state directory |

How to start the server and install agents is described in [`README.md`](README.md).

## 8. Not built yet

These parts are designed but do not exist in the code today:
- **User sign-in and roles:** an `app_user` table, cookie sessions with antiforgery, the roles Admin and Viewer, a
  bootstrap Admin, and the login and users screens. Until then the host and metric endpoints stay open and
  Development-only (section 3), and the host tables have no `created_by` or `revoked_by` columns.
- **A full enrollment screen** in the UI with revoke actions; today the UI has a Create host dialog that shows the
  code once, and an Archived page.
- **Distribution:** published agent builds, install scripts for Linux and Windows, and a published server image.

## 9. What the system deliberately does not do

- No microservices, message broker, or API gateway: it is one backend process and one database.
- No analytics screens or research calculations in the application: the UI is operational, and the traffic
  analysis runs outside it, in `analytics/`.
- No WebSockets: the UI polls.

## 10. Where the code lives

```text
src/
  Monitoring.Shared/
    Metrics/          MetricPoint, MetricKind
    Bits/             BitWriter, BitReader (ref struct)
    Gorilla/          GorillaEncoderState, GorillaEncoder, GorillaDecoder
    Filters/          ILossyFilter, SwingFilter, DeadbandFilter, PassThroughFilter, AnchorPolicy
    Reconstruction/   SignalReconstructor (lines for Swing and pass-through, steps for Deadband)
    Protocol/         ProtocolConstants, AlgorithmId, BatchHeader, SeriesSection, BatchEnvelopeWriter, BatchEnvelopeReader, EnvelopeError, RawPointCodec
    Contracts/        HTTP DTOs: Host, Enrollment, Metric
  Monitoring.Agent/
    Program.cs, Worker.cs, AgentOptions.cs, appsettings*.json   run, enroll, mock-feed, and replay modes, 1 Hz loop, flush timer
    Collectors/       IMetricCollector, CollectorFactory, DiskCollector, MetricMath, Linux/ (/proc parsers and collectors), Windows/ (PDH query and collectors)
    Pipeline/         SeriesPipeline, FilterFactory, BatchAssembler, RawBatchAssembler, AgentPipeline, TraceRecorder
    Outbox/           IOutbox, SqliteOutbox, InMemoryOutbox
    Transport/        BatchSender, BackoffPolicy, OutboxSender, EnrollmentClient
    Mock/             MockTraceGenerator (profiles mixed, idle, load), TraceExporter, MockFeedCommand, TraceReader, TraceReplay, ReplayCommand
    Credentials/      AgentCredential, credential stores (file with mode 0600, DPAPI)
    Cli/              EnrollCommand
  Monitoring.Backend/
    Program.cs        composition root: authentication, rate limiting, routes, migrations at startup
    Endpoints/        Agent (enroll, batches), Host, Metric, Health, Spa
    Auth/             AuthPolicies, AgentTokenAuthenticationHandler, AgentTokenCache, TokenFormat, SecretHasher
    Enrollment/       EnrollmentService
    Ingest/           IngestService, TransientDatabaseRetry, BatchValidator, SampleWriter, ParsedBatch
    Hosts/            HostService, HostQueryService, HostStatusCalculator
    Metrics/          MetricQueryService
    Data/             MonitoringDbContext, Entities/, Configurations/, Migrations/
    wwwroot/          the built SPA, produced by the image build, not committed
  Monitoring.Web/
    src/api/          the API client: client, errors, types, hosts, metrics
    src/pages/        HostList, HostDetail, ArchivedHosts, NotFound
    src/components/   AppShell, StatusChip, CurrentValueCard, MetricChart, TimeRangeSelect, CreateHostDialog, EnrollmentCodeDialog, HostDangerZone, ConfirmDialog, states/
    src/hooks/        usePolling, useHosts, useHostMetrics
tests/
  Monitoring.Tests.Unit/   Bits, Gorilla, Filters, Reconstruction, Protocol, Metrics, Agent, Backend
  e2e/                     scripts and SQL for the e2e and live workflows, the load generator
```

Root files: `Dockerfile`, `docker-compose.yml`, `docker-compose.dev.yml`, `docker-compose.test.yml`, `.env.example`,
`Result_Log.md` (measured results), and `analytics/` (the traffic analysis: scripts and SQL in git, the generated
`analytics/results/` and the 30-day dataset traces outside git; see `analytics/README.md`).

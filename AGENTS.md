# AGENTS.md

Guidelines for AI developer tools working on this repository.

## 1. Source of Truth

- Read the document that matches the task before implementing anything:

| Task area | Read |
|---|---|
| Project overview, running the server and installing agents | `./README.md` |
| Components, authentication, endpoints, data model, configuration, what is not built yet | `./ARCHITECTURE.md` |
| Agent pipeline, filters, Gorilla codec, batch envelope, reconstruction | `./TELEMETRY_PIPELINE.md` |
| Traffic analysis: how to run it and what it measures | `./analytics/README.md` |
| CI workflows and the live traffic run on GitHub Actions | `./.github/workflows/README.md` |
| Measured results | `./Result_Log.md` |

- `ARCHITECTURE.md` describes the code as it is today. This file also describes the target product (section 3);
  `ARCHITECTURE.md` section 8 lists the parts of that target that are not built yet.
- If these files disagree, ask the developer instead of guessing.
- Items marked "Proposed" in the detail documents are not approved. Do not implement them without developer approval.
- Do not invent requirements, metrics, or protocol fields that are not described in the context files.

## 2. Product Overview

The application is a cross-platform server monitoring system. It consists of an agent installed on monitored hosts and a central web application, similar in spirit to Jenkins (a controller with a web UI plus registered agents).

The project is a monolith. Do not split it into microservices and do not introduce service-to-service messaging, API gateways, or similar infrastructure.

### 2.1 Scope

The fixed application stack is:
- Agent: .NET 10 Worker Service, C#.
- Backend: ASP.NET Core Minimal API, C#.
- Frontend: React + TypeScript + MUI. Do not use Tailwind.
- Storage: PostgreSQL + TimescaleDB.
- Shared library: protocol envelope, codecs, filters, DTOs, and utilities.

The application UI is operational, not analytical. Research calculations for X/Y and plots remain outside the application, in `analytics/` (Python).

The research compares agent traffic only: bytes on the wire against the reconstruction error. Database size is not part of it, because the backend stores the full reconstructed 1 Hz series whatever the agent sends.

## 3. Architecture

The application has three layers plus the agent.

```text
Monitored host
  Agent (Worker Service)
        |  binary HTTP POST (batched)
        v
  Backend (ASP.NET Core Minimal API)  <----  Frontend (Web UI)
        |
        v
  Data (PostgreSQL + TimescaleDB)
```

### 3.1 Agent

- .NET Worker Service running as a background service on Linux (systemd) and Windows (Windows Service).
- Collects host metrics at 1 Hz, filters and encodes them, and sends batches to the backend.
- Authenticates to the backend with a per-host agent token obtained during enrollment. The token never appears in logs or exceptions.
- Keeps unsent batches in a local outbox (SQLite by default) while the backend is unreachable.
- Filter modes: `swing`, `deadband`, `gorilla` (lossless only), and `raw` (16-byte points to the raw route, the baseline of the traffic analysis only).
- Commands: `enroll`, `run`, and the research tools `mock-feed` (mock traces) and `replay` (offline replay of a trace through the shared pipeline and reconstruction, no backend needed). The research tools must stay byte-identical to the real pipeline.

### 3.2 Backend

- ASP.NET Core Minimal API.
- Ingest endpoint for agent batches: validate, decode, reconstruct, store. Idempotent by batch ID. Transient database conflicts (deadlocks, serialization failures) are retried.
- Query endpoints for the frontend: hosts, host status, metric series.
- Two authentication schemes, one per channel: cookie session for users (roles `Admin` and `Viewer`) and agent token for agents. Each endpoint group names its scheme and policy explicitly.
- Agent enrollment (one-time code exchanged for an agent token), token revocation, and user management for Admins.
- Simple deployment: the whole application must be runnable with a single command (for example Docker Compose).
- Current state: the agent token scheme, enrollment, and revocation are built. User sign-in, roles, and user management are not; until then the host and metric endpoints exist only in Development. Mark temporary shortcuts in code with `TODO(user-auth)`.

### 3.3 Frontend (Web UI)

- Operational dashboard, not an analytics tool.
- Required screens: login, host list with online/offline status, host detail with current values and time-series charts of stored metrics, agent enrollment (create a host and obtain its one-time enrollment code), and an Admin-only users screen (create user, set role, disable).
- The UI consumes the backend API only, from the same origin, with the session cookie. It never talks to the database directly and never stores credentials in JavaScript-accessible storage.
- Keep the UI simple and consistent. Do not build custom analytical views or error-bound plotters.
- Frontend stack is fixed (see 2.1). Approved additions: `react-router` (routing), `@mui/x-charts` (charts), Vitest and Testing Library (tests). Any other new dependency needs developer approval first.

### 3.4 Data

- One PostgreSQL database with the TimescaleDB extension and two schemas: `app` (users, hosts, enrollment codes, agent credentials) and `telemetry` (metric series, samples hypertable, batches, per-batch counters).
- Schema changes go through versioned EF Core migrations. TimescaleDB-specific statements are raw SQL inside migrations.
- Enrollment codes and agent secrets are stored only as hashes.

## 4. Solution Structure

- `Monitoring.Agent`: Worker Service.
- `Monitoring.Backend`: Minimal API (ingest, query, auth).
- `Monitoring.Shared`: DTOs, codecs, filters, protocol envelope, reconstruction, utilities.
- `Monitoring.Web`: frontend project.
- `Monitoring.Tests.Unit`: xUnit tests.

Outside the .NET solution:
- `analytics/`: the traffic analysis (Python), its tests, datasets, and results.
- `tests/e2e/`, `docker/`: scripts, SQL, and images for the e2e and live workflows.
- `.github/workflows/`: `e2e.yml` and `live.yml`.

Rules:
- The agent and backend reference `Monitoring.Shared`. They never reference each other.
- Do not add new projects without asking.
- Folder layout inside the projects is described in `ARCHITECTURE.md` section 10.

## 5. Technical Rules (.NET 10, C# 12)

- Avoid heap allocations in the hot path (collection, filtering, binary encoding).
- Use `Span<T>`, `ReadOnlySpan<T>`, `Memory<T>`, and `ref struct` for buffer and bitstream work.
- Use `ArrayPool<byte>.Shared` or `stackalloc` for temporary buffers.
- Use `System.Numerics.BitOperations` (`LeadingZeroCount`, `TrailingZeroCount`) for bit-level encoding.
- Keep `MetricPoint` a 16-byte value type: `struct MetricPoint(long Timestamp, double Value)`.
- Avoid boxing and unnecessary `object` casts in streaming code.

## 6. Design Patterns

- Adapter: `IMetricCollector` isolates OS-specific code (Linux `/proc`, Windows PDH).
- Strategy: `ILossyFilter` with `SwingFilter` and `DeadbandFilter` implementations, configured by an error bound epsilon, plus `PassThroughFilter` for lossless mode. The filter also owns anchor flushes.
- Pipeline: collection, lossy filtering, anchor injection, Gorilla encoding, HTTP batch.
- Envelope: binary framing with a structured header (magic bytes, protocol version, batch ID, host ID, algorithm ID) and per-series sections.

## 7. Testing Requirements

- Every codec (`BitWriter`, `BitReader`, Gorilla encoder/decoder) must have round-trip xUnit tests: `Decode(Encode(x)) == x`.
- Every lossy filter must have tests proving that the maximum absolute error never exceeds epsilon, using the same reconstruction implementation as the backend.
- Backend endpoints need tests for authentication, authorization by role, invalid payloads, and duplicate batch IDs. Cross-channel misuse (user cookie on agent routes, agent token on user routes) must be rejected.
- Backend tests use Testcontainers with TimescaleDB, so they need Docker. When Docker is not available locally, say so; CI runs them.
- The offline replay must count the same body bytes as the real feed; keep `TraceReplayTests` passing.
- Changes in `analytics/` need the Python tests: `python -m unittest discover -s analytics/tests`.

## 8. Code Style

- Modern C# 12: primary constructors, file-scoped namespaces, collection expressions, pattern matching.
- Keep methods small and readable.
- Comment only non-obvious math or bitwise logic.
- No emoji in code, comments, commit messages, or documentation.
- All code, comments, and documentation are written in English.
- Text files use LF line endings (`.gitattributes`, `.editorconfig`).

## 9. Documentation and Results

- Human-facing documents (`README.md`, `ARCHITECTURE.md`, `TELEMETRY_PIPELINE.md`, the READMEs) are written for people: plain explanations, current state only.
- Measured results go to `Result_Log.md`. Always report the error Y next to a reduction X.
- Name things by what they are (traffic analysis, dataset, live run, user authentication). Do not write project phases, task numbers, or decision IDs into code, comments, docs, file or folder names, or reports.
- Large 30-day dataset traces are gitignored; their manifests and the live traces are committed.

## 10. Working Rules

- Do not run `git add`, `git commit`, `git push`, or merges without the developer's explicit permission. The developer commits and signs their own commits; propose a one-line commit message.
- Do not read `.env` or any other file with secrets. `.env.example` may be read.
- Long runs (the day-long live run, full dataset sweeps) are started by the developer; AI tools only verify that they start and smoke-check them.

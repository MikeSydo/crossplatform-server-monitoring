# AGENTS.md

Guidelines for AI developer tools working on this repository.

## 1. Source of Truth

- Read `./GOAL.md` to find the current section and task, then `./COURSEWORK_CONTEXT.md` before implementing anything. It defines the algorithms, math definitions, binary protocol, and domain terminology.
- Detail documents extend it. Read the one that matches the task:

| Task area | Read |
|---|---|
| What is done and what is next (sections, tasks, decisions, results) | `./GOAL.md` |
| Components, authentication, endpoints and roles, data model, deployment | `./ARCHITECTURE.md` |
| Agent pipeline, filters, Gorilla codec, batch envelope | `./TELEMETRY_PIPELINE.md` |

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

The application UI is operational, not analytical. Research calculations for X/Y and plots remain outside the application.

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

- .NET Worker Service running as a background service on Linux and Windows.
- Collects host metrics at 1 Hz, filters and encodes them, and sends batches to the backend.
- Authenticates to the backend with a per-host agent token obtained during enrollment. The token never appears in logs or exceptions.

### 3.2 Backend

- ASP.NET Core Minimal API.
- Ingest endpoint for agent batches: validate, decode, reconstruct, store. Idempotent by batch ID.
- Query endpoints for the frontend: hosts, host status, metric series.
- Two authentication schemes, one per channel: cookie session for users (roles `Admin` and `Viewer`) and agent token for agents. Each endpoint group names its scheme and policy explicitly.
- Agent enrollment (one-time code exchanged for an agent token), token revocation, and user management for Admins.
- Simple deployment: the whole application must be runnable with a single command (for example Docker Compose).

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
- Strategy: `ILossyFilter` with `SwingFilter` and `Deadband` implementations, configured by an error bound epsilon. The filter also owns anchor flushes.
- Pipeline: collection, lossy filtering, anchor injection, Gorilla encoding, HTTP batch.
- Envelope: binary framing with a structured header (magic bytes, protocol version, batch ID, host ID, algorithm ID) and per-series sections.

## 7. Testing Requirements

- Every codec (`BitWriter`, `BitReader`, Gorilla encoder/decoder) must have round-trip xUnit tests: `Decode(Encode(x)) == x`.
- Every lossy filter must have tests proving that the maximum absolute error never exceeds epsilon, using the same reconstruction implementation as the backend.
- Backend endpoints need tests for authentication, authorization by role, invalid payloads, and duplicate batch IDs. Cross-channel misuse (user cookie on agent routes, agent token on user routes) must be rejected.

## 8. Code Style

- Modern C# 12: primary constructors, file-scoped namespaces, collection expressions, pattern matching.
- Keep methods small and readable.
- Comment only non-obvious math or bitwise logic.
- No emoji in code, comments, commit messages, or documentation.
- All code, comments, and documentation are written in English.

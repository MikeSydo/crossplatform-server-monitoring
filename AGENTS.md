# AGENTS.md

Guidelines for AI developer tools working on this repository.

## 1. Source of Truth

- Read `./COURSEWORK_CONTEXT.md` before implementing anything. It defines the algorithms, math definitions, binary protocol, and domain terminology.
- If this file and `COURSEWORK_CONTEXT.md` disagree, ask the developer instead of guessing.
- Do not invent requirements, metrics, or protocol fields that are not described in the context file.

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
- Authenticates to the backend with a per-host token issued during enrollment.

### 3.2 Backend

- ASP.NET Core Minimal API.
- Ingest endpoint for agent batches: validate, decode, reconstruct, store.
- Query endpoints for the frontend: hosts, host status, metric series.
- User authentication and authorization for the web UI.
- Agent enrollment and token management.
- Simple deployment: the whole application must be runnable with a single command (for example Docker Compose).

### 3.3 Frontend (Web UI)

- Operational dashboard, not an analytics tool.
- Required screens: login, host list with online/offline status, host detail with current values and time-series charts of stored metrics, agent enrollment (create a host and obtain its token).
- The UI consumes the backend API only. It never talks to the database directly.
- Keep the UI simple and consistent. Do not build custom analytical views or error-bound plotters.
- The frontend framework is an open decision. Ask the developer before choosing one.

### 3.4 Data

- PostgreSQL with the TimescaleDB extension.
- Stores hosts, users, agent tokens, and metric series (hypertable).
- Schema changes go through versioned migrations.

## 4. Solution Structure

- `Monitoring.Agent`: Worker Service.
- `Monitoring.Backend`: Minimal API (ingest, query, auth).
- `Monitoring.Shared`: DTOs, codecs, filters, protocol envelope, utilities.
- `Monitoring.Web`: frontend project.
- `Monitoring.Tests.Unit`: xUnit tests.

Rules:
- The agent and backend reference `Monitoring.Shared`. They never reference each other.
- Do not add new projects without asking.

## 5. Technical Rules (.NET 10, C# 12)

- Avoid heap allocations in the hot path (collection, filtering, binary encoding).
- Use `Span<T>`, `ReadOnlySpan<T>`, `Memory<T>`, and `ref struct` for buffer and bitstream work.
- Use `ArrayPool<byte>.Shared` or `stackalloc` for temporary buffers.
- Use `System.Numerics.BitOperations` (`LeadingZeroCount`, `TrailingZeroCount`) for bit-level encoding.
- Keep `MetricPoint` a 16-byte value type: `struct MetricPoint(long Timestamp, double Value)`.
- Avoid boxing and unnecessary `object` casts in streaming code.

## 6. Design Patterns

- Adapter: `IMetricCollector` isolates OS-specific code (Linux `/proc`, Windows PDH).
- Strategy: `ILossyFilter` with `SwingFilter` and `Deadband` implementations, configured by an error bound epsilon.
- Pipeline: collection, lossy filtering, anchor injection, Gorilla encoding, HTTP batch.
- Envelope: binary framing with a structured header (magic bytes, protocol version, batch ID, host ID, algorithm ID).

## 7. Testing Requirements

- Every codec (`BitWriter`, `BitReader`, Gorilla encoder/decoder) must have round-trip xUnit tests: `Decode(Encode(x)) == x`.
- Every lossy filter must have tests proving that the maximum absolute error never exceeds epsilon.
- Backend endpoints need tests for authentication, invalid payloads, and duplicate batch IDs.

## 8. Code Style

- Modern C# 12: primary constructors, file-scoped namespaces, collection expressions, pattern matching.
- Keep methods small and readable.
- Comment only non-obvious math or bitwise logic.
- No emoji in code, comments, commit messages, or documentation.
- All code, comments, and documentation are written in English.

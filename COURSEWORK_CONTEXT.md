# COURSEWORK_CONTEXT.md

Reference document for the coursework project. It is the single source of truth for scope, application architecture, research model, binary protocol, and experiment design. Application description and research description are kept in separate parts on purpose.

Detail documents (they extend this file and must not contradict it):
- `ARCHITECTURE.md`: components, authentication, flows, authorization, data model, deployment.
- `TELEMETRY_PIPELINE.md`: agent pipeline stages, filter and codec rules, batch envelope layout.

---

# Part A. Application

## A1. Passport

- Topic (Ukrainian): "Кросплатформна система моніторингу серверів з оптимізацією телеметричних даних на боці джерела"
- Topic (English): "Cross-platform server monitoring system with source-side telemetry optimization."
- Domain: Computer Science / Software Engineering
- Project: monolith, monorepo.

## A2. Product Description

A monitoring system made of an agent and a central web application, similar in spirit to Jenkins: a controller with a web UI, user authentication, and enrolled agents. The agent runs on a monitored host, collects CPU, RAM, disk, and network metrics, reduces telemetry volume at the source, and sends it to the backend. The web UI shows hosts and their metrics.

## A3. Application Architecture

```text
Monitored host
  Agent (.NET Worker Service)
        |  binary HTTP POST (batched, 10-30 s)
        v
  Backend (ASP.NET Core Minimal API)  <----  Frontend (Web UI)
        |
        v
  Data (PostgreSQL + TimescaleDB)
```

| Layer | Responsibility |
|---|---|
| Agent | Collect metrics at 1 Hz, apply lossy filter, inject anchor points, encode, batch, send |
| Backend | Ingest (validate, decode, reconstruct, store), query API, user auth, agent enrollment and tokens |
| Frontend | Login, host list with status, host detail with metric charts, agent enrollment |
| Data | One database, two schemas: `app` (users, hosts, enrollment codes, agent credentials) and `telemetry` (metric series, samples as a TimescaleDB hypertable, per-batch counters) |

Notes:
- The frontend talks only to the backend API.
- The backend stores enough per-batch information (payload size, point counts, algorithm ID, epsilon) to support the research evaluation in Part B.
- Deployment must be simple: the whole application starts with a single command (for example Docker Compose).

### A3.1 Access model

- Two global user roles: `Admin` (manages users, hosts, enrollment, token revocation) and `Viewer` (read-only). There is no per-host access control.
- Web UI authentication: cookie session (ASP.NET Core cookie authentication, same origin as the API, antiforgery header on state-changing requests).
- Agent authentication: a separate per-host agent token sent as a bearer credential. It is valid only for the agent routes. A user session is never valid on agent routes and the reverse.
- Agent enrollment: an Admin creates a host and receives a one-time enrollment code with a short lifetime. The agent exchanges the code for a long-lived agent token. The database stores only hashes of codes and tokens.
- Full flows and the endpoint-to-role matrix are in `ARCHITECTURE.md`.

## A4. Technology Stack

- Agent: .NET 10 Worker Service (C#)
- Backend: ASP.NET Core Minimal API (C#)
- Frontend: React + TypeScript + MUI
- Shared library: binary codecs (`Span<T>`, `ref struct BitWriter` / `BitReader`), filters, protocol envelope
- Storage: PostgreSQL + TimescaleDB
- Transport: HTTP POST, binary payload batches, 10-30 s interval
- Target OS: Linux (primary: `/proc/stat`, `/proc/meminfo`, `/proc/net/dev`) and Windows (secondary: Performance Counters / PDH). macOS is out of scope.

## A5. Agent Processing Pipeline

1. Sampling (1 Hz): `IMetricCollector` adapts OS calls into a stream of `MetricPoint` (`long Timestamp`, `double Value`).
2. Stage 1, lossy filter: Swing Filter (piecewise linear approximation, O(1) time and space) or Deadband. Guarantees maximum absolute error not greater than epsilon.
3. Anchor injection: force a knot if nothing was sent for `T_max = 60 s`. The anchor is produced by the filter (a flush of the open segment), so the error bound still holds.
4. Stage 2, lossless encoder: Gorilla.
   - Timestamps: delta-of-delta with prefix headers `0`, `10`, `110`, `1110`, `1111`.
   - Values: XOR encoding with leading/trailing zero counts.
   - One self-contained stream per metric series per batch.
5. Transport: bitstreams packed into a batch envelope (magic bytes `MS`, host ID, batch ID, protocol version, algorithm ID, per-series sections).
6. Ingest: backend unpacks the batch, decodes the streams, reconstructs the signal, and stores it. The reconstruction method is selected by algorithm ID: linear interpolation between Swing knots, step-hold after Deadband knots. The same implementation is used by the backend and by the error-bound tests.

Stage-by-stage rules, byte layout, and open protocol items are in `TELEMETRY_PIPELINE.md`.

## A6. MoSCoW Scope

Must-have:
- Cross-platform Worker Service for Linux (`/proc`) and Windows (PDH).
- Swing Filter and Deadband with configurable epsilon.
- Anchor points with `T_max = 60 s`.
- Streaming Gorilla encoder/decoder on `Span<byte>`.
- HTTP POST batch transport with binary header.
- Backend: ingest, decoding, reconstruction, query API.
- Authentication for users and agents, agent enrollment, global roles `Admin` and `Viewer` enforced on the server.
- Web UI: login, host list and status, host detail with metric charts.
- xUnit tests: codec round trip, error bound compliance.

Should-have:
- Local SQLite buffer on the agent for batch retention during network loss.
- Minimal Admin-only users screen (create user, set role, disable). Pending developer approval.

Could-have:
- PMC filter as an extra benchmark.

Out of scope:
- macOS support.
- Slide Filter and Chimp encoding.
- Analytical dashboards or error-bound plotters in the application UI.
- AI, machine learning, anomaly detection.
- Microservice decomposition.

---

# Part B. Research and Evaluation

This part describes the coursework research. It is independent of the application architecture. The application only has to expose the data needed for these measurements.

## B1. Research Question and Hypothesis

Research question: what network traffic reduction X (%) can a two-stage Swing Filter + Gorilla pipeline achieve compared to uncompressed binary transmission, for different metric types (CPU, RAM, network rate), while satisfying a maximum error bound Y_max <= epsilon?

Working hypothesis (targets to be verified by measurement, not established results): X of 50-80% for smoothly changing metrics (RAM, disk) and 30-50% for fluctuating metrics (CPU, network rate) against raw binary at 16 bytes per point, with Y_max <= epsilon.

## B2. Evaluation Metrics

Traffic reduction:

```text
X = (1 - B_wire(proposed) / B_wire(baseline level 2)) * 100%
```

Reconstruction error:

```text
Y_max = max over i of |v(t_i) - v_hat(t_i)|
Constraint: Y_max <= epsilon
Y_norm = Y_max / (V_max - V_min) * 100% (normalized, for comparing metrics with different units)
MAE = (1/N) * sum |v(t_i) - v_hat(t_i)|
RMSE = sqrt((1/N) * sum (v(t_i) - v_hat(t_i))^2)
```

Byte accounting: `B_wire` is the length of the HTTP request body (stored as `payload_bytes`), envelope included. HTTP headers and TLS framing are excluded. X is reported in two forms: streams only (codec efficiency) and full body (what the network carries).

## B3. Baseline Levels

| Level | Format | Encoding | Approx. point size | Purpose |
|---|---|---|---|---|
| 1 | Raw JSON | Array of objects, for example `[{"t":1710000000,"v":45.2}]` | about 50-80 bytes | Overhead of an unoptimized REST API |
| 2 | Raw uncompressed binary | `long Timestamp` + `double Value` | 16 bytes | Primary scientific baseline |
| 3 | Lossless binary | Gorilla without dropping points (Y = 0) | about 1.5-3 bytes (estimate) | Pure codec efficiency |
| 4 | Proposed | Swing Filter + Gorilla (Y_max <= epsilon) | about 0.2-0.8 bytes (estimate) | Proposed pipeline |

Point sizes for levels 3 and 4 are planning estimates and must be replaced by measured values.

## B4. Experiment Rules

- Compare all levels on the same recorded traces.
- Report X and Y per metric type, not only as an average.
- Always report Y next to X. A reduction figure without an error bound is not a valid result.
- Count wire payload bytes and state explicitly whether HTTP headers and batch overhead are included.
- Include unit tests proving Y_max <= epsilon for every configuration reported.

## B5. Analysis Tooling

Analysis is done outside the application:
- SQL (DataGrip / DBeaver) against PostgreSQL/TimescaleDB for X, Y_max, and Y_norm queries.
- Python / Jupyter for trade-off plots used in the written work.
- Parquet files may be used for recorded experimental traces.

The application code does not contain analytics features.

Data available for these queries: `telemetry.batch_series` holds per batch and series the epsilon, raw point count (N for level 2), knot count, anchor count and stream length; `telemetry.ingest_batch` holds `payload_bytes` and the algorithm ID. The original 1 Hz signal is never transmitted, so Y_max, MAE, and RMSE are computed from recorded traces by running the same filter over the same trace, not from the database alone.

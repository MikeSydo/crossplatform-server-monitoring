# COURSEWORK_CONTEXT.md

Reference document for the coursework project. It is the single source of truth for scope, application architecture, research model, binary protocol, and experiment design. Application description and research description are kept in separate parts on purpose.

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
| Data | Hosts, users, agent tokens, metric series (TimescaleDB hypertable), byte counters per batch |

Notes:
- The frontend talks only to the backend API.
- The backend stores enough per-batch information (payload size, point counts, algorithm ID, epsilon) to support the research evaluation in Part B.
- Deployment must be simple: the whole application starts with a single command (for example Docker Compose).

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
3. Anchor injection: force a point if nothing was sent for `T_max = 60 s`.
4. Stage 2, lossless encoder: Gorilla.
   - Timestamps: delta-of-delta with prefix headers `0`, `10`, `110`, `1110`, `1111`.
   - Values: XOR encoding with leading/trailing zero counts.
5. Transport: bitstream packed into a batch envelope (magic bytes `MS`, host ID, batch ID, protocol version, algorithm ID).
6. Ingest: backend unpacks the batch, decodes the stream, reconstructs the signal by linear interpolation, and stores it.

## A6. MoSCoW Scope

Must-have:
- Cross-platform Worker Service for Linux (`/proc`) and Windows (PDH).
- Swing Filter and Deadband with configurable epsilon.
- Anchor points with `T_max = 60 s`.
- Streaming Gorilla encoder/decoder on `Span<byte>`.
- HTTP POST batch transport with binary header.
- Backend: ingest, decoding, reconstruction, query API.
- Authentication for users and agents, agent enrollment.
- Web UI: login, host list and status, host detail with metric charts.
- xUnit tests: codec round trip, error bound compliance.

Should-have:
- Local SQLite buffer on the agent for batch retention during network loss.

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

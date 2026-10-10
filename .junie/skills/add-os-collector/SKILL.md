---
name: add-os-collector
description: Add or modify a Linux or Windows operating-system metric collector behind IMetricCollector.
---

# Add OS collector

Use this skill when implementing a Linux `/proc` collector, a Windows PDH/performance-counter collector, or shared collector parsing logic.

## Before coding

1. Read `COURSEWORK_CONTEXT.md` and section 2 of `TELEMETRY_PIPELINE.md`.
2. Locate `IMetricCollector`, metric identifiers, and the agent sampling pipeline.
3. Confirm the target operating system and metric definition.
4. Confirm units, timestamp source, sampling interval, and counter semantics.

## Metric definitions

| Series | Linux | Windows | Unit |
|---|---|---|---|
| `cpu.usage` | deltas of the aggregate `cpu` line in `/proc/stat` | PDH `\Processor(_Total)\% Processor Time` | percent |
| `mem.used` | `(MemTotal - MemAvailable) / MemTotal` from `/proc/meminfo` | `GlobalMemoryStatusEx` | percent |
| `disk.used` | `DriveInfo` | `DriveInfo` | percent |
| `net.rx`, `net.tx` | byte-counter deltas in `/proc/net/dev` over measured elapsed time, excluding `lo` | PDH `Bytes Received/sec`, `Bytes Sent/sec` | bytes per second |

## Implementation requirements

- Keep OS-specific code behind `IMetricCollector`. The collector returns `MetricPoint` with a whole-second Unix timestamp.
- Do not call `/proc`, PDH, or other OS APIs from filtering, encoding, transport, or backend code.
- Keep Linux support primary and Windows support secondary as specified by the coursework context.
- Parse input through small testable functions rather than embedding parsing inside the collection loop.
- Delta-based metrics return no point on the first tick. A counter that goes backwards (reset, interface down, wraparound) skips one sample instead of emitting a negative or huge value.
- Divide rates by the measured elapsed time, not by an assumed 1 s.
- Handle missing fields, malformed values, and unavailable interfaces explicitly.
- A missed tick must stay visible as a time gap so the filter can flush.
- Do not expose secrets or host tokens in logs.
- Avoid unnecessary allocations during periodic collection: reuse a pooled buffer and parse spans.

## Required tests

Add platform-independent tests for:

- valid sample parsing;
- missing fields;
- malformed numbers;
- whitespace and line-order variations where applicable;
- first tick without a previous counter;
- counter reset;
- counter overflow or wraparound;
- zero elapsed time;
- unavailable network interfaces;
- unit conversion and expected metric ranges.

Do not require Linux or Windows kernel APIs in unit tests. Use representative text fixtures and injected abstractions.

## Verification

Run parser tests on every platform and platform-specific tests only when the required operating system APIs are available. Use `finish-task-checklist` before completion.

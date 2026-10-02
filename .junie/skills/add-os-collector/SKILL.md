---
name: add-os-collector
description: Add or modify a Linux or Windows operating-system metric collector behind IMetricCollector.
---

# Add OS collector

Use this skill when implementing a Linux `/proc` collector, a Windows PDH/performance-counter collector, or shared collector parsing logic.

## Before coding

1. Read `COURSEWORK_CONTEXT.md`.
3. Locate `IMetricCollector`, metric identifiers, and the agent sampling pipeline.
4. Confirm the target operating system and metric definition.
5. Confirm units, timestamp source, sampling interval, and counter semantics.

## Implementation requirements

- Keep OS-specific code behind `IMetricCollector`.
- Do not call `/proc`, PDH, or other OS APIs from filtering, encoding, transport, or backend code.
- Keep Linux support primary and Windows support secondary as specified by the coursework context.
- Support the required Linux sources:
    - `/proc/stat`;
    - `/proc/meminfo`;
    - `/proc/net/dev`.
- Use PDH or the established Windows performance-counter abstraction for Windows.
- Parse input through small testable functions rather than embedding parsing inside the collection loop.
- Handle missing fields, malformed values, unavailable interfaces, counter resets, and counter overflow explicitly.
- Use monotonic counter deltas only when the metric definition requires a rate.
- Do not expose secrets or host tokens in logs.
- Avoid unnecessary allocations during periodic collection.

## Required tests

Add platform-independent tests for:

- valid sample parsing;
- missing fields;
- malformed numbers;
- whitespace and line-order variations where applicable;
- counter reset;
- counter overflow or wraparound;
- zero elapsed time;
- unavailable network interfaces;
- unit conversion and expected metric ranges.

Do not require Linux or Windows kernel APIs in unit tests. Use representative text fixtures and injected abstractions.

## Verification

Run parser tests on every platform and platform-specific tests only when the required operating system APIs are available. Use `finish-task-checklist` before completion.
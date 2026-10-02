---
name: implement-gorilla-codec
description: Implement or modify the Gorilla timestamp and floating-point codec in Monitoring.Shared with boundary-focused tests.
---

# Implement Gorilla codec

Use this skill when implementing or changing the Gorilla encoder, decoder, bit writer, bit reader, or related wire-format code.

## Before coding

1. Read `COURSEWORK_CONTEXT.md`.
2. Read `.junie/rules/shared.md` and `.agents/rules/tests.md`.
3. Locate the existing shared protocol and codec abstractions.
4. Confirm whether the requested change modifies the wire format. If it does, stop and ask for approval and a protocol version bump.
5. Identify the existing buffer ownership and allocation strategy.

## Implementation requirements

- Keep codec code in `Monitoring.Shared`.
- Keep `BitWriter` and `BitReader` as `ref struct` types when they operate over spans.
- Support streaming over caller-provided buffers.
- Avoid heap allocations in the encoding and decoding hot path.
- Preserve the specified timestamp delta-of-delta prefixes:
    - `0`;
    - `10`;
    - `110`;
    - `1110`;
    - `1111`.
- Encode values using IEEE 754 bit representations and XOR-based compression.
- Preserve exact values for the lossless codec, including signed zero where the protocol requires it.
- Validate buffer boundaries and reject truncated or malformed input.
- Do not log tokens, credentials, or raw sensitive payloads.

## Required tests

Add or update deterministic xUnit tests for:

- a single point;
- the first timestamp;
- constant timestamp intervals;
- each delta-of-delta prefix boundary;
- positive and negative timestamp deltas where supported;
- repeated equal values;
- zero XOR;
- changing leading and trailing zero windows;
- very small and very large floating-point values;
- `NaN`, positive infinity, and negative infinity if the project contract permits them;
- truncated input;
- insufficient output buffer;
- `Decode(Encode(points)) == points`.

## Verification

Run the shared-library build and all affected codec tests. Use `finish-task-checklist` before completion.
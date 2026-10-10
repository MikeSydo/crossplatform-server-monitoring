---
name: implement-gorilla-codec
description: Implement or modify the Gorilla timestamp and floating-point codec in Monitoring.Shared with boundary-focused tests.
---

# Implement Gorilla codec

Use this skill when implementing or changing the Gorilla encoder, decoder, bit writer, bit reader, or related wire-format code.

## Before coding

1. Read `COURSEWORK_CONTEXT.md` and sections 5 and 6 of `TELEMETRY_PIPELINE.md`.
2. Read `.junie/rules/shared.md` and `.junie/rules/tests.md`.
3. Locate the existing shared protocol and codec abstractions.
4. Confirm whether the requested change modifies the wire format. If it does, stop and ask for approval and a protocol version bump.
5. Identify the existing buffer ownership and allocation strategy.

## Implementation requirements

- Keep codec code in `Monitoring.Shared`.
- Keep `BitWriter` and `BitReader` as `ref struct` types when they operate over spans. Keep the encoder state (previous timestamp, previous delta, previous value bits, leading and trailing zeros, bit position) in a plain struct, and create a `BitWriter` over the buffer for each append.
- Support streaming over caller-provided buffers. Rent per-series buffers from `ArrayPool<byte>.Shared`.
- Avoid heap allocations in the encoding and decoding hot path.
- One stream covers one series in one batch and is self-contained. The first knot is written in full (64-bit timestamp, 64-bit value). Do not chain state across batches.
- Preserve the specified timestamp delta-of-delta prefixes:
    - `0` for D = 0;
    - `10` with 7 bits for [-63, 64];
    - `110` with 9 bits for [-255, 256];
    - `1110` with 12 bits for [-2047, 2048];
    - `1111` with 32 bits otherwise.
- Encode values using IEEE 754 bit representations and XOR-based compression: `0` for XOR = 0, `10` to reuse the previous window, `11` with a 5-bit leading-zero count (capped at 31) and a 6-bit length (64 stored as 0) for a new window.
- Preserve exact values for the lossless codec, including signed zero where the protocol requires it.
- The decoder takes the knot count from the section header. Validate buffer boundaries and reject truncated or malformed input.
- Do not log tokens, credentials, or raw sensitive payloads.

## Required tests

Add or update deterministic xUnit tests for:

- a single point;
- the first timestamp;
- constant timestamp intervals;
- each delta-of-delta prefix boundary (-63, 64, -64, 65, -255, 256, 257, -2047, 2048, 2049);
- a gap after a restart (large delta);
- positive and negative timestamp deltas where supported;
- repeated equal values;
- zero XOR;
- window reuse versus a new window;
- changing leading and trailing zero windows, including leading zeros above 31;
- very small and very large floating-point values;
- `+0.0` and `-0.0`;
- `NaN`, positive infinity, and negative infinity if the project contract permits them;
- truncated input;
- insufficient output buffer;
- `Decode(Encode(points)) == points`.

## Verification

Run the shared-library build and all affected codec tests. Use `finish-task-checklist` before completion.

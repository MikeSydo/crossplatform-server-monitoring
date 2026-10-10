---
name: implement-lossy-filter
description: Implement or modify an epsilon-bounded lossy filter and prove its reconstruction error using deterministic tests.
---

# Implement lossy filter

Use this skill when implementing or changing `ILossyFilter`, `SwingFilter`, `Deadband`, anchor flushes, or reconstruction-related behavior.

## Before coding

1. Read `COURSEWORK_CONTEXT.md` and sections 3 and 4 of `TELEMETRY_PIPELINE.md`.
2. Read `.junie/rules/agent.md`, `.junie/rules/shared.md`, and `.junie/rules/tests.md`.
3. Locate the existing filter interfaces and the shared reconstruction code.
4. Confirm the meaning and units of epsilon.
5. Confirm that the backend and tests use the same reconstruction implementation, selected by algorithm ID.

## Implementation requirements

- Keep the filter independent of ASP.NET, EF Core, Worker Service, and UI frameworks.
- Implement the `ILossyFilter` contract: `TryAdd`, `TryFlush`, `Reset`, `Epsilon`, `Algorithm`.
- Preserve the configured maximum absolute error bound epsilon for every raw sample.
- Keep the filter O(1) in additional state and time per input point where required by the existing design.
- Reconstruction follows the filter: linear interpolation between Swing knots, step-hold after Deadband knots. Never reconstruct Deadband output with linear interpolation, because that breaks epsilon.
- An anchor is `TryFlush`, called when no knot was emitted for `T_max = 60 s`. For Swing it closes the open segment with a value inside the current slope interval. For Deadband it repeats the last emitted value. Never inject a raw sample beside the filter.
- A gap of more than 2 s between samples flushes and resets the filter. The backend must not bridge it.
- Do not silently change epsilon semantics, reconstruction rules, or anchor behavior.
- Do not perform research aggregation or X/Y calculations in the application.
- Avoid unnecessary allocations in the sampling and filtering hot path.
- Preserve deterministic behavior for identical input sequences.
- Value-rounding inside the allowed interval is approved only as a phase 3 experiment, as a separate algorithm ID (see `GOAL.md`, decision A14). Do not implement it in earlier phases.

## Required tests

Use deterministic synthetic traces covering:

- constant values;
- a single step;
- monotonic growth;
- monotonic decrease;
- alternating values;
- noisy values (fixed seed);
- long intervals requiring an anchor;
- gaps and timestamps with non-uniform spacing where supported;
- the Deadband counterexample (epsilon 1, samples 10, 10, 10, 10, 20) showing why step-hold is required.

For every reported configuration:

1. Run the filter, including anchor flushes.
2. Reconstruct the signal with the shared implementation for that filter's algorithm ID.
3. Compare every original sample with its reconstructed value.
4. Assert that `Y_max <= epsilon`, using an explicitly documented floating-point tolerance only where necessary.
5. Verify that anchor flushes do not violate the error guarantee and that knots are never more than `T_max` apart.

## Verification

Run the shared-library build and all filter tests. Use `finish-task-checklist` before completion.

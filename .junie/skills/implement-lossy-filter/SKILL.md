---
name: implement-lossy-filter
description: Implement or modify an epsilon-bounded lossy filter and prove its reconstruction error using deterministic tests.
---

# Implement lossy filter

Use this skill when implementing or changing `ILossyFilter`, `SwingFilter`, `Deadband`, anchor injection, or reconstruction-related behavior.

## Before coding

1. Read `COURSEWORK_CONTEXT.md`.
2. Read `.junie/rules/agent.md`, `.junie/rules/shared.md`, and `.junie/rules/tests.md`.
3. Locate the existing filter interfaces and reconstruction code.
4. Confirm the meaning and units of epsilon.
5. Confirm that the backend and tests use the same reconstruction method.

## Implementation requirements

- Keep the filter independent of ASP.NET, EF Core, Worker Service, and UI frameworks.
- Preserve the configured maximum absolute error bound epsilon.
- Keep the filter O(1) in additional state and time per input point where required by the existing design.
- Do not silently change epsilon semantics, interpolation rules, or anchor behavior.
- Inject an anchor when no point has been emitted for `T_max = 60 s`.
- Do not perform research aggregation or X/Y calculations in the application.
- Avoid unnecessary allocations in the sampling and filtering hot path.
- Preserve deterministic behavior for identical input sequences.

## Required tests

Use deterministic synthetic traces covering:

- constant values;
- a single step;
- monotonic growth;
- monotonic decrease;
- alternating values;
- noisy values;
- long intervals requiring an anchor;
- timestamps with non-uniform spacing where supported.

For every reported configuration:

1. Run the filter.
2. Reconstruct the signal with the same linear interpolation used by the backend.
3. Compare every original sample with its reconstructed value.
4. Assert that `Y_max <= epsilon`, using an explicitly documented floating-point tolerance only where necessary.
5. Verify that anchor injection does not violate the error guarantee.

## Verification

Run the shared-library build and all filter tests. Use `finish-task-checklist` before completion.
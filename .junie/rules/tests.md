---
trigger: glob
globs:
  - "**/Monitoring.Tests.Unit/**"
  - "**/*.Tests.cs"
  - "**/*Tests.cs"
---

# Testing discipline

- Every codec (BitWriter, BitReader, Gorilla encoder/decoder) must have round-trip xUnit tests: Decode(Encode(x)) == x for representative inputs including edge cases (first timestamp, delta-of-delta boundaries, zero XOR, NaN/Inf where applicable).
- Every lossy filter configuration must have tests proving that the maximum absolute error never exceeds epsilon. Use synthetic traces (constant, step, noise, monotonic growth) and the same reconstruction method (linear interpolation) as the backend.
- Backend endpoints must have tests for: successful authenticated requests, unauthenticated requests, invalid payloads, and duplicate batch IDs.
- Do not weaken, skip, or disable tests to make builds pass. Fix the implementation or tests instead.
- Use deterministic seeds for any randomized or noisy test data. Tests must be repeatable across environments.
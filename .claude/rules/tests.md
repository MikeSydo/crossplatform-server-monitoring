---
trigger: glob
globs:
  - "**/Monitoring.Tests.Unit/**"
  - "**/*.Tests.cs"
  - "**/*Tests.cs"
---

# Testing discipline

- Every codec (BitWriter, BitReader, Gorilla encoder/decoder) must have round-trip xUnit tests: Decode(Encode(x)) == x for representative inputs including edge cases (first timestamp, delta-of-delta boundaries, zero XOR, NaN/Inf where applicable).
- Every lossy filter configuration must have tests proving that the maximum absolute error never exceeds epsilon. Use synthetic traces (constant, step, noise, monotonic growth) and the reconstruction implementation from Monitoring.Shared selected by algorithm ID: linear for Swing, step-hold for Deadband.
- Anchor tests: on a flat trace knots are exactly T_max apart, and no two knots are ever more than T_max apart.
- Envelope tests: round trip, plus rejection of bad magic, unknown version, unknown algorithm, truncated sections, and stream length beyond the body. A batch with zero series must parse and ingest without writing samples.
- Backend endpoint tests run through WebApplicationFactory (Microsoft.AspNetCore.Mvc.Testing).
- Backend endpoints must have tests for: successful authenticated requests, unauthenticated requests, wrong role (Viewer on Admin routes gives 403), cross-channel misuse (user cookie on agent routes, agent token on user routes), missing antiforgery header, revoked or expired credentials, invalid payloads, host ID mismatch between envelope and token, and duplicate batch IDs.
- Do not weaken, skip, or disable tests to make builds pass. Fix the implementation or tests instead.
- Use deterministic seeds for any randomized or noisy test data. Tests must be repeatable across environments.

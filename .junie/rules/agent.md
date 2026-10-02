---
trigger: glob
globs:
  - "**/Monitoring.Agent/**"
---

# Agent pipeline discipline

- Respect the canonical pipeline order: Adapter (IMetricCollector), Strategy (ILossyFilter), Pipeline (collection, lossy filtering, anchor injection, Gorilla encoding, HTTP batch).
- Isolate OS-specific code (Linux /proc, Windows PDH) behind IMetricCollector. Do not call OS APIs directly outside this adapter.
- Avoid heap allocations in hot paths (collection, filtering, binary encoding). Prefer Span<T>, ReadOnlySpan<T>, Memory<T>, ref struct, ArrayPool<byte>.Shared, and stackalloc where appropriate.
- Never log or expose raw tokens, host IDs, or other secrets. Tokens must not appear in logs, exceptions, or diagnostics.
- Keep MetricPoint a 16-byte value type: struct MetricPoint(long Timestamp, double Value).
- Anchor points must be injected when no data was sent for T_max = 60 s.
- Do not change the wire format or protocol envelope without explicit developer approval and a version bump.
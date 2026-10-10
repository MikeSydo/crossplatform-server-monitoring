---
trigger: glob
globs:
  - "**/Monitoring.Agent/**"
---

# Agent pipeline discipline

Read `TELEMETRY_PIPELINE.md` before changing pipeline code.

- Respect the canonical pipeline order: Adapter (IMetricCollector), Strategy (ILossyFilter), Pipeline (collection, lossy filtering, anchor injection, Gorilla encoding, envelope, outbox, HTTP batch).
- Run one independent pipeline per metric series: its own filter, epsilon, anchor policy, and Gorilla encoder state. Streams meet only when the batch is sealed.
- Isolate OS-specific code (Linux /proc, Windows PDH) behind IMetricCollector. Do not call OS APIs directly outside this adapter.
- Avoid heap allocations in hot paths (collection, filtering, binary encoding). Prefer Span<T>, ReadOnlySpan<T>, Memory<T>, ref struct, ArrayPool<byte>.Shared, and stackalloc where appropriate.
- Never log or expose raw tokens, enrollment codes, host IDs, or other secrets. Tokens must not appear in logs, exceptions, or diagnostics. Store the agent token only in the agent state directory (file mode 0600 on Linux, DPAPI on Windows), never in appsettings files.
- Keep MetricPoint a 16-byte value type: struct MetricPoint(long Timestamp, double Value).
- Anchor points must be produced when no knot was emitted for T_max = 60 s. An anchor is a flush of the filter (ILossyFilter.TryFlush), never a raw sample injected beside the filter, so the epsilon guarantee holds.
- A gap of more than 2 s between samples makes the filter flush and reset. Never bridge a gap.
- Send one batch at a time, oldest first. Handle responses as specified: 2xx delete, 400 dead-letter, 401 stop and wait for re-enrollment, 429/5xx/timeout retry with backoff and jitter.
- Idle heartbeat: when no batch was sent for T_max, seal an empty batch (series count 0) at the next flush tick. Do not send empty batches otherwise.
- Each batch stream is self-contained. Do not carry Gorilla state across batches.
- Do not change the wire format or protocol envelope without explicit developer approval and a version bump. Items marked Proposed in TELEMETRY_PIPELINE.md are not approved.

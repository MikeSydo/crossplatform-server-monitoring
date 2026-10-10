---
trigger: glob
globs:
  - "**/Monitoring.Shared/**"
---

# Shared library and protocol discipline

Read `TELEMETRY_PIPELINE.md` before changing filters, codecs, or the envelope.

- Do not introduce dependencies on ASP.NET, Worker Service, EF Core, or UI frameworks in Monitoring.Shared.
- Implement codecs (BitWriter, BitReader, Gorilla encoder/decoder) as ref struct operating on Span<byte> / ReadOnlySpan<byte>. Keep encoder state in a plain struct, because a ref struct cannot be stored in a field.
- Treat the wire format as a stable contract. Any change to the protocol envelope, magic bytes, header fields, section layout, or encoding rules requires explicit developer approval and a version bump.
- Keep epsilon (error bound) as an explicit configuration parameter used consistently by filters, tests, and documentation.
- Reconstruction lives here and exists once. The backend and the error-bound tests call the same implementation. The method follows the algorithm ID: linear interpolation for Swing, step-hold for Deadband.
- ILossyFilter exposes TryAdd, TryFlush, and Reset. Anchors are filter flushes.
- Decoders must reject truncated, oversized, or malformed input without throwing on valid data paths and without unbounded allocation.
- Do not add new DTOs or protocol fields without checking COURSEWORK_CONTEXT.md and asking if the change affects the research model.

---
trigger: glob
globs:
  - "**/Monitoring.Shared/**"
---

# Shared library and protocol discipline

- Do not introduce dependencies on ASP.NET, Worker Service, EF Core, or UI frameworks in Monitoring.Shared.
- Implement codecs (BitWriter, BitReader, Gorilla encoder/decoder) as ref struct operating on Span<byte> / ReadOnlySpan<byte>.
- Treat the wire format as a stable contract. Any change to the protocol envelope, magic bytes, header fields, or encoding rules requires explicit developer approval and a version bump.
- Keep epsilon (error bound) as an explicit configuration parameter used consistently by filters, tests, and documentation.
- Do not add new DTOs or protocol fields without checking COURSEWORK_CONTEXT.md and asking if the change affects the research model.
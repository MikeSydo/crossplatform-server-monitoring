---
trigger: glob
globs:
  - "**/Monitoring.Backend/**"
---

# Backend API and ingest discipline

- Use ASP.NET Core Minimal API as defined in the coursework context.
- Ingest endpoint must: validate the batch, decode the Gorilla stream, reconstruct the signal by linear interpolation, and store the result.
- Enforce idempotency by batch ID. Duplicate batch IDs must be rejected or handled without creating duplicate metric points.
- Authenticate both users (web UI) and agents (per-host tokens). Do not expose ingest or enrollment endpoints without authentication.
- Store per-batch metadata required for research evaluation (payload size, point counts, algorithm ID, epsilon).
- Do not add query endpoints or aggregations that compute X/Y reduction metrics. Research calculations remain outside the application.
- Keep deployment simple: the application must remain runnable with a single command such as Docker Compose.
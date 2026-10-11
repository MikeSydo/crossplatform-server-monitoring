---
trigger: glob
globs:
  - "**/Monitoring.Backend/**"
---

# Backend API and ingest discipline

Read `ARCHITECTURE.md` (authentication, authorization matrix, data model) before changing the backend.

- Use ASP.NET Core Minimal API as defined in the coursework context.
- Two authentication schemes: Cookie for users and AgentToken for agents. Every endpoint group names its scheme and policy explicitly. No endpoint accepts both. A user cookie must be rejected on agent routes and an agent token on user routes.
- Authorization is by global role: AdminOnly and ViewerOrAdmin policies. There is no per-host access control. The UI hides controls, the server enforces policies.
- State-changing cookie endpoints require the antiforgery header (X-XSRF-TOKEN). Cookies are HttpOnly, Secure, SameSite=Strict.
- Enrollment codes, agent secrets, and passwords are stored only as hashes. Compare hashes in fixed time. Return plain codes and tokens only once in the enrollment response. Never log them or put them in URLs.
- Ingest endpoint must: authenticate the agent, check that the envelope host ID equals the host_id claim, validate the batch, decode the Gorilla streams, reconstruct the signal with the method selected by algorithm ID (linear for Swing, step-hold for Deadband) using the implementation in Monitoring.Shared, and store the result.
- Accept batches with zero series (idle heartbeat). They update host.last_seen_at and write no samples. Host status is Online if any batch arrived within T_max + 2 flush intervals.
- Enforce idempotency by batch ID: insert the ingest_batch row first with ON CONFLICT DO NOTHING in the same transaction as the samples. A duplicate returns success and writes nothing else.
- Store per-batch metadata required for research evaluation (payload size, algorithm ID, and per series epsilon, raw count, knot count, anchor count, stream length).
- Do not add query endpoints or aggregations that compute X/Y reduction metrics. Research calculations remain outside the application.
- Use schema-qualified names (app.*, telemetry.*). Hosts are archived, never deleted.
- Keep deployment simple: the application must remain runnable with a single command such as Docker Compose.

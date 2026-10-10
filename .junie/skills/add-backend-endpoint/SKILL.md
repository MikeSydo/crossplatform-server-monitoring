---
name: add-backend-endpoint
description: Add an authenticated ASP.NET Core Minimal API endpoint while preserving validation, authorization, idempotency, and application boundaries.
---

# Add backend endpoint

Use this skill when adding or modifying an endpoint in `Monitoring.Backend`.

## Before coding

1. Read `COURSEWORK_CONTEXT.md` and the authentication, authorization matrix, and flow sections of `ARCHITECTURE.md`.
2. Identify the channel: user (cookie), agent (agent token), enrollment, ingest, or metric query.
3. Confirm the request and response contract and the path. A new or changed path is a public contract change and needs approval.
4. Confirm the scheme and policy: `AdminOnly`, `ViewerOrAdmin`, or the agent policy. Check the matrix. A new endpoint inherits its group policy.
5. Check whether the endpoint requires a database schema change. If so, stop and use `add-db-migration`.

## Implementation procedure

1. Define or locate the request and response DTOs in the appropriate project.
2. Put the endpoint in the correct group so that authentication scheme and policy apply before any input is processed. No endpoint accepts both channels.
3. For state-changing cookie endpoints require the antiforgery header (`X-XSRF-TOKEN`).
4. Validate route parameters, headers, content type, body size, and payload structure.
5. Map validated input to an application operation.
6. Keep database access behind the existing data-access boundary and use schema-qualified tables.
7. Return consistent status codes and problem details. Do not reveal whether a user exists.
8. Return tokens or enrollment codes only in the enrollment responses, once. Never log them. Store only hashes.
9. For ingest, follow the ingest flow in `ARCHITECTURE.md`: verify that the envelope host ID equals the `host_id` claim, insert `ingest_batch` first with `ON CONFLICT DO NOTHING` in the same transaction as the samples, reconstruct with the shared implementation selected by algorithm ID, and record the per-batch counters.
10. Do not add application endpoints that calculate research metrics X, Y_max, Y_norm, MAE, or RMSE.
11. Update `ARCHITECTURE.md` when the approved contract changes.

## Required tests

Cover the applicable cases:

- successful authenticated request;
- missing or invalid credentials;
- wrong role (Viewer on an Admin route returns 403);
- cross-channel misuse (user cookie on an agent route, agent token on a user route);
- missing antiforgery header on a state-changing cookie request;
- revoked, expired, or already used credential or code;
- malformed route or query parameters;
- invalid request body;
- unsupported content type;
- oversized payload;
- not-found resource;
- duplicate batch ID for ingest and host ID mismatch;
- database failure handling;
- response contract and status code.

Use test authentication fixtures rather than bypassing authorization in production code.

## Verification

Run backend unit and integration tests, then use `finish-task-checklist`.

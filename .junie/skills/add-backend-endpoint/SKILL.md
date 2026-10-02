---
name: add-backend-endpoint
description: Add an authenticated ASP.NET Core Minimal API endpoint while preserving validation, authorization, idempotency, and application boundaries.
---

# Add backend endpoint

Use this skill when adding or modifying an endpoint in `Monitoring.Backend`.

## Before coding

1. Read `COURSEWORK_CONTEXT.md`.
2. Identify whether the endpoint is for users, junie, enrollment, ingest, or metric queries. 
3. Confirm the request and response contract. 
4. Confirm authentication and authorization requirements. 
5. Check whether the endpoint requires a database schema change. If so, stop and use `add-db-migration`.

## Implementation procedure

1. Define or locate the request and response DTOs in the appropriate project.
2. Add authentication and authorization before processing protected input.
3. Validate route parameters, headers, content type, body size, and payload structure.
4. Map validated input to an application operation.
5. Keep database access behind the existing data-access boundary.
6. Return consistent status codes and problem details.
7. Do not return tokens or sensitive data unless the enrollment contract explicitly requires it.
8. For ingest, preserve batch ID idempotency and record required batch metadata.
9. Do not add application endpoints that calculate research metrics X, Y_max, Y_norm, MAE, or RMSE.
10. Add API documentation only when it reflects the approved contract.

## Required tests

Cover the applicable cases:

- successful authenticated request;
- missing or invalid credentials;
- insufficient permissions;
- malformed route or query parameters;
- invalid request body;
- unsupported content type;
- oversized payload;
- not-found resource;
- duplicate batch ID for ingest;
- database failure handling;
- response contract and status code.

Use test authentication fixtures rather than bypassing authorization in production code.

## Verification

Run backend unit and integration tests, then use `finish-task-checklist`.
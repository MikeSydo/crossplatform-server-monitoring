---
name: add-db-migration
description: Add a versioned EF Core database migration and any required TimescaleDB SQL without changing the schema implicitly.
---

# Add database migration

Use this skill when changing PostgreSQL or TimescaleDB schema.

## Before coding

1. Read `COURSEWORK_CONTEXT.md` and the data model section of `ARCHITECTURE.md`.
2. Identify the affected schema (`app` or `telemetry`), entities, indexes, constraints, and retention requirements.
3. Confirm whether the change is required by the approved application contract.
4. Stop and ask before changing protocol fields, stored metric semantics, authentication storage, or research metadata.

## Implementation requirements

- Use EF Core migrations for versioned schema changes.
- Keep two schemas: `app` (users, hosts, enrollment codes, agent credentials) and `telemetry` (metric series, samples, batches, per-batch counters). Use schema-qualified names.
- Keep PostgreSQL and TimescaleDB assumptions explicit.
- Create the hypertable, compression settings, and compression policy through deliberate raw SQL in the migration. `metric_sample` primary key must include the time column.
- Seed lookup tables (`metric_kind`, `codec_algorithm`) in migrations. `codec_algorithm.id` must equal the envelope algorithm ID.
- Make migrations safe to review and deterministic.
- Name migrations clearly according to the actual schema change.
- Add required foreign keys (RESTRICT, no cascading deletes over telemetry), unique constraints, indexes, and check constraints (`role`, `status`).
- Preserve `UNIQUE (host_id, batch_uid)` on `ingest_batch` for ingest idempotency.
- Preserve the partial unique index that allows one active credential per host.
- Store enrollment codes and agent secrets only as hashes (`bytea`).
- Store the per-batch metadata required by the coursework context in `ingest_batch` and `batch_series`.
- Do not put secrets, connection strings, or credentials in migration files.
- Do not modify an existing applied migration. Add a new migration instead.
- Do not mix unrelated schema changes into one migration.

## Required verification

1. Generate the migration and inspect the generated code.
2. Review all raw SQL for quoting, idempotency, and rollback behavior.
3. Test applying the migration to a clean database.
4. Test applying it to a representative existing database when available.
5. Verify indexes, constraints, hypertable status, and compression settings.
6. Update the ER diagram and design points in `ARCHITECTURE.md` when the schema changes.

Use `finish-task-checklist` before completion.

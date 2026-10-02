---
name: add-db-migration
description: Add a versioned EF Core database migration and any required TimescaleDB SQL without changing the schema implicitly.
---

# Add database migration

Use this skill when changing PostgreSQL or TimescaleDB schema.

## Before coding

1. Read `COURSEWORK_CONTEXT.md`. 
2. Identify the affected entities, indexes, constraints, and retention requirements. 
3. Confirm whether the change is required by the approved application contract. 
4. Stop and ask before changing protocol fields, stored metric semantics, or research metadata.

## Implementation requirements

- Use EF Core migrations for versioned schema changes.
- Keep PostgreSQL and TimescaleDB assumptions explicit.
- Create hypertables and other TimescaleDB-specific structures through deliberate raw SQL in the migration when required.
- Make migrations safe to review and deterministic.
- Name migrations clearly according to the actual schema change.
- Add required foreign keys, unique constraints, indexes, and check constraints.
- Preserve batch ID uniqueness for ingest idempotency.
- Store the per-batch metadata required by the coursework context.
- Do not put secrets, connection strings, or credentials in migration files.
- Do not modify an existing applied migration. Add a new migration instead.
- Do not mix unrelated schema changes into one migration.

## Required verification

1. Generate the migration and inspect the generated code.
2. Review all raw SQL for quoting, idempotency, and rollback behavior.
3. Test applying the migration to a clean database.
4. Test applying it to a representative existing database when available.
5. Verify indexes and constraints.
6. Update documentation when the public data contract changes.

Use `finish-task-checklist` before completion.
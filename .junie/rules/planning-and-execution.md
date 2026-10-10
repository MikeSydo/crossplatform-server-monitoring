---
trigger: always_on
---

# Planning and execution

- Read `GOAL.md` first. Work on the current phase only, and update its checkboxes, Current focus, and Progress log when a task is verified. Do not start a later phase before the developer confirms the gate.
- Classify work as small, ordinary, or architectural before editing.
- For small work, state the intended files and verification briefly. For ordinary work, provide a concise implementation plan. For architectural work, stop for explicit approval before changing boundaries, protocols, schemas, authentication, or dependencies.
- Changes to authentication schemes, token or code handling, roles, the batch envelope, or the database schema are architectural.
- Read the detail document for the area first: ARCHITECTURE.md for backend, frontend, auth, and data; TELEMETRY_PIPELINE.md for the agent pipeline and protocol.
- Make the smallest coherent diff. Do not perform unrelated refactors or formatting churn.
- Stop and ask when requirements conflict, a new dependency/project/framework is needed, data could be destructive, or a protocol/schema/security decision is underspecified.
- Run relevant build and tests before considering implementation complete.

---
trigger: always_on
---

# Planning and execution

- Classify work as small, ordinary, or architectural before editing.
- For small work, state the intended files and verification briefly. For ordinary work, provide a concise implementation plan. For architectural work, stop for explicit approval before changing boundaries, protocols, schemas, or dependencies.
- Make the smallest coherent diff. Do not perform unrelated refactors or formatting churn.
- Stop and ask when requirements conflict, a new dependency/project/framework is needed, data could be destructive, or a protocol/schema/security decision is underspecified.
- Run relevant build and tests before considering implementation complete.
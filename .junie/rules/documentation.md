---
trigger: model_decision
---

# Documentation discipline

- Write all code comments, commit messages, and documentation in English. Do not use emoji in code, comments, commit messages, or documentation.
- `GOAL.md` tracks progress, decisions, and results. Keep it current. It must not duplicate design detail from the other documents.
- Document hierarchy: COURSEWORK_CONTEXT.md (scope, protocol, research) and AGENTS.md (rules) are the sources of truth. ARCHITECTURE.md and TELEMETRY_PIPELINE.md hold detail and extend them. Put a fact in one place and refer to it from the others.
- Do not duplicate the content of COURSEWORK_CONTEXT.md or AGENTS.md in other documents. Refer to them instead.
- When the protocol, DTOs, or architecture change, update the relevant sections in COURSEWORK_CONTEXT.md, AGENTS.md, ARCHITECTURE.md, or TELEMETRY_PIPELINE.md before merging. Auth or endpoint changes go to ARCHITECTURE.md, pipeline and envelope changes to TELEMETRY_PIPELINE.md, scope and research changes to COURSEWORK_CONTEXT.md.
- Keep Proposed items marked as Proposed until the developer approves them. Move them into the decided text only on approval.
- Keep documentation concise and focused on decisions, constraints, and usage. Avoid restating obvious code behavior.
- If a documentation change conflicts with existing context, stop and ask the developer before proceeding.

---
name: finish-task-checklist
description: Complete the final verification of an implementation task, including rule compliance, build, tests, and diff review.
---

# Finish task checklist

Use this skill before declaring an implementation task complete.

## Procedure

1. Read the applicable files in `.junie/rules/`.
2. Re-read `AGENTS.md` and `COURSEWORK_CONTEXT.md`, plus `ARCHITECTURE.md` or `TELEMETRY_PIPELINE.md` for the touched area, when the task changes architecture, protocol, schema, authentication, or documented requirements.
3. Inspect the final diff.
4. Confirm that only files relevant to the task were changed, and that line endings and file encoding match the existing files.
5. Build the affected projects.
6. Run the relevant tests.
7. Check for compiler warnings, skipped tests, disabled tests, and accidental debug output.
8. Check that secrets, tokens, enrollment codes, credentials, and personal machine paths are not present in changed files, logs, or test output.
9. Verify that documentation is updated in the right place when a public contract, protocol, schema, endpoint, or behavior changed, and that no fact is duplicated across documents.
10. Confirm that no item marked Proposed in the detail documents was implemented without approval.
11. Update `GOAL.md`: tick the verified task, add a Progress log line with the evidence, update Current focus, and list any temporary shortcut introduced.
12. Report the commands executed and their results.

## Stop conditions

Stop and ask the developer instead of finishing when:

- requirements conflict;
- a protocol or database schema change was made without approval;
- a new dependency, project, or framework was introduced without approval;
- tests were weakened or skipped;
- the build or tests fail and the cause is not resolved;
- unrelated files were modified.

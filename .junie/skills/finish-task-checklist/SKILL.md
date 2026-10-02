---
name: finish-task-checklist
description: Complete the final verification of an implementation task, including rule compliance, build, tests, and diff review.
---

# Finish task checklist

Use this skill before declaring an implementation task complete.

## Procedure

1. Read the applicable files in `.junie/rules/`.
2. Re-read `AGENTS.md` and `COURSEWORK_CONTEXT.md` when the task changes architecture, protocol, schema, or documented requirements.
3. Inspect the final diff.
4. Confirm that only files relevant to the task were changed.
5. Build the affected projects.
6. Run the relevant tests.
7. Check for compiler warnings, skipped tests, disabled tests, and accidental debug output.
8. Check that secrets, tokens, credentials, and personal machine paths are not present in changed files.
9. Verify that documentation is updated when a public contract, protocol, schema, or behavior changed.
10. Report the commands executed and their results.

## Stop conditions

Stop and ask the developer instead of finishing when:

- requirements conflict;
- a protocol or database schema change was made without approval;
- a new dependency, project, or framework was introduced without approval;
- tests were weakened or skipped;
- the build or tests fail and the cause is not resolved;
- unrelated files were modified.
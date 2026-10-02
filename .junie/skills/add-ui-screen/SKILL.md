---
name: add-ui-screen
description: Add an operational React and TypeScript screen using MUI and the existing backend API client.
---

# Add UI screen

Use this skill when adding or modifying a screen in `Monitoring.Web`.

## Before coding

1. Read `COURSEWORK_CONTEXT.md`. 
2. Identify which required screen is being implemented:
    - login;
    - host list and online/offline status;
    - host detail with current values and time-series charts;
    - agent enrollment.
3. Locate the existing routing, theme, API client, authentication state, and shared components. 
4. Confirm that the backend endpoint and response contract already exist.

## Implementation requirements

- Use React with TypeScript strict mode.
- Use MUI components and the existing MUI theme.
- Keep API calls in the dedicated API client layer.
- Do not access the database directly.
- Implement loading, error, empty, and success states.
- Handle expired or missing authentication consistently.
- Keep the screen operational and concise.
- For charts, display stored metric series without adding research analytics or error-bound plotters.
- Preserve keyboard accessibility, readable labels, and responsive layout.
- Avoid adding runtime dependencies. Ask before introducing routing, state-management, charting, or styling packages not already approved.
- Do not place tokens or credentials in logs, URLs, or error messages.

## Required verification

Test:

- loading state;
- successful data rendering;
- empty state;
- API error;
- unauthorized response;
- relevant form validation;
- basic keyboard navigation and accessible labels.

Run the TypeScript check, frontend tests, and production build. Use `finish-task-checklist` before completion.
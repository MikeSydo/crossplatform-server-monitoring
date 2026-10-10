---
name: add-ui-screen
description: Add an operational React and TypeScript screen using MUI and the existing backend API client.
---

# Add UI screen

Use this skill when adding or modifying a screen in `Monitoring.Web`.

## Before coding

1. Read `COURSEWORK_CONTEXT.md` and the authentication and flow sections of `ARCHITECTURE.md`.
2. Identify which required screen is being implemented:
    - login;
    - host list and online/offline status;
    - host detail with current values and time-series charts;
    - agent enrollment (create host, show the one-time enrollment code).
   The Admin users screen is Proposed. Do not build it without approval.
3. Locate the existing routing, theme, API client, authentication state, and shared components.
4. Confirm that the backend endpoint and response contract already exist.

## Implementation requirements

- Use React with TypeScript strict mode.
- Use MUI components and the existing MUI theme.
- Keep API calls in the dedicated API client layer. It calls the same-origin API with the session cookie and sends `X-XSRF-TOKEN` on state-changing requests.
- Do not store credentials or tokens in localStorage, sessionStorage, or JavaScript variables.
- Do not access the database directly.
- Read the current user and role from `GET /api/auth/me`. Hide Admin-only actions for Viewers, and treat that as presentation only.
- Handle 401 by returning to the login screen and 403 with a clear permission message.
- Implement loading, error, empty, and success states.
- Host list refreshes by polling about every 15 s while the tab is visible. Status values: Online, Offline, Pending, Revoked, Archived.
- Show the enrollment code once, with a copy action and the agent command. Do not put it in a URL, log, or persisted state.
- Keep the screen operational and concise.
- For charts, display stored metric series without adding research analytics or error-bound plotters. Request at most the number of points the chart can draw (`maxPoints`) and render gaps as breaks.
- Preserve keyboard accessibility, readable labels, and responsive layout.
- Avoid adding runtime dependencies. `react-router` and `@mui/x-charts` are Proposed, not approved. Ask before introducing routing, state-management, charting, or styling packages.

## Required verification

Test:

- loading state;
- successful data rendering;
- empty state;
- API error;
- unauthorized (401) and forbidden (403) responses;
- role-dependent controls for Admin and Viewer;
- relevant form validation;
- basic keyboard navigation and accessible labels.

Run the TypeScript check, frontend tests, and production build. Use `finish-task-checklist` before completion.

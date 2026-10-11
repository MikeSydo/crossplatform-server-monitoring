---
trigger: glob
globs:
  - "**/Monitoring.Web/**"
---

# Frontend discipline (React + TypeScript + MUI)

- Use TypeScript in strict mode. Do not introduce JavaScript-only files or disable strict checks without asking.
- Use only MUI for UI components. Do not add Tailwind, custom CSS frameworks, or low-level styling libraries.
- Access data only through a dedicated API client layer that calls the backend HTTP API on the same origin. Do not talk to the database directly.
- Authentication is the session cookie. Do not store credentials or tokens in localStorage, sessionStorage, or JavaScript variables. Send the X-XSRF-TOKEN header on POST, PATCH, and DELETE.
- Get the current user and role from GET /api/auth/me. Role-aware rendering only hides controls. Never treat it as security.
- A 401 response sends the user to the login screen. A 403 shows a clear permission message.
- Show an enrollment code only once, right after creation, and never put it in a URL or log.
- Implement exactly the required screens: login, host list with online/offline status, host detail with current values and time-series charts, agent enrollment (create host and obtain its one-time enrollment code), and the Admin-only users screen (create user, set role, disable).
- Keep the UI operational, not analytical. Do not add custom analytical views, error-bound plotters, or research dashboards.
- Approved dependencies: react-router, @mui/x-charts, Vitest, Testing Library. Do not add any other runtime dependency (state management, styling, etc.) without asking first. Prefer MUI and existing patterns.

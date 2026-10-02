---
trigger: glob
globs:
  - "**/Monitoring.Web/**"
---

# Frontend discipline (React + TypeScript + MUI)

- Use TypeScript in strict mode. Do not introduce JavaScript-only files or disable strict checks without asking.
- Use only MUI for UI components. Do not add Tailwind, custom CSS frameworks, or low-level styling libraries.
- Access data only through a dedicated API client layer that calls the backend HTTP API. Do not talk to the database directly.
- Implement exactly the required screens: login, host list with online/offline status, host detail with current values and time-series charts, agent enrollment (create host and obtain token).
- Keep the UI operational, not analytical. Do not add custom analytical views, error-bound plotters, or research dashboards.
- Do not add new runtime dependencies (state management, charting, routing, etc.) without asking first. Prefer MUI and existing patterns.
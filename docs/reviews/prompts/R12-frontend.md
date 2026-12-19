# R12-frontend: Front end (Angular)
Reasoning: Medium. Only if the web part exists.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: web/orbit-web.
Check: architecture (feature libs, no HTTP in components), state management, security (no tokens in browser storage, XSS sinks, CSP compatibility, CSRF header handling, step-up flow), error and ProblemDetails handling, Arabic RTL and English completeness, hard-coded text, accessibility (WCAG 2.2 AA: keyboard, labels, contrast, focus), performance (bundle size, lazy routes, change detection), tests (component, e2e journeys), browser support, and dead code.

Write docs/reviews/reports/R12-frontend.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```

# R06-security: Security (OWASP ASVS Level 2)
Reasoning: High. The most important review for a production marketplace.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: backend, BFF, Keycloak configuration, front end, CI.
Use docs/reviews/checklists/security-asvs-l2.md as the structure and fill its table (Pass, Fail, Partial, N/A, with evidence) in the report.
Also check: authentication and session design against docs/spec/01-architecture-rules.md (BFF, token lifetimes, refresh rotation and reuse detection, revocation, step-up); authorization on every endpoint (default deny, resource checks, IDOR); CSRF, XSS, CSP and security headers; input validation and injection; webhook signature and replay protection; rate limiting; secrets and configuration; cryptography and PII protection; logging without secrets or PII; dependency and container vulnerabilities from the evidence folder.
Add a short STRIDE threat model for login, checkout, payout and webhooks, with the gaps.

Write docs/reviews/reports/R06-security.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```

# R14-documentation: Documentation and drift
Reasoning: Medium. Docs that lie are worse than none.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: docs.
Compare docs/spec, docs/adr and docs/plans with the code: drift in module responsibilities, event names, endpoints, state machines and numbers. Check that every decision in ADR-0017 is implemented, ADRs exist for decisions made during the build, API and AsyncAPI docs match, runbooks and onboarding notes exist, and AGENTS.md reflects reality. Output a list of documents to update and which side (docs or code) is wrong.

Write docs/reviews/reports/R14-documentation.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```

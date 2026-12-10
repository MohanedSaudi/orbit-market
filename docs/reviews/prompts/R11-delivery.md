# R11-delivery: CI/CD, supply chain, deployment
Reasoning: Medium. Protects the road to production.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: .github/workflows, Dockerfiles, Helm and deploy folders, dependency management.
Check: workflow permissions, pinned actions, secrets handling, required checks, build reproducibility (locked restore), SBOM and signing, container hardening (non-root, minimal image, no secrets), image scanning, environments and promotion, database migration strategy and rollback, zero-downtime deploy and health gates, config per environment, dependency licenses (no banned or commercial surprises) and vulnerabilities from the evidence folder.

Write docs/reviews/reports/R11-delivery.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```

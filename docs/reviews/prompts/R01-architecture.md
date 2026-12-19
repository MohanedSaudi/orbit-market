# R01-architecture: Architecture conformance
Reasoning: High. Boundaries are what keeps a modular monolith extractable.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: all modules and building blocks.
Check against docs/spec/01-architecture-rules.md and docs/adr: layer and module reference rules (read the .csproj files), schema isolation and database roles, feature folders, CQRS split, Result pattern and exception use, dispatcher and pipeline order, sealed and internal by default, TimeProvider and CancellationToken, vertical-slice modules, public API usage between modules (only Contracts, no call chains deeper than one hop).
Find violations the architecture tests do NOT catch, and gaps in the architecture tests themselves. Run the architecture tests. Use docs/reviews/checklists/dotnet-code-review.md.

Write docs/reviews/reports/R01-architecture.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```

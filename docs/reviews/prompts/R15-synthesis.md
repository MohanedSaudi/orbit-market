# R15-synthesis: Synthesis and go / no-go
Reasoning: High. Run last, in a fresh chat.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: docs/reviews only (reports and findings-register.csv). Do not read source code unless a finding is unclear.
Do: deduplicate and normalize findings; check severities against the charter; group by theme and root cause; list what blocks launch; produce a remediation roadmap with tickets (ID, title, severity, effort, suggested model tier, dependencies), ordered by risk and effort; list accepted-risk candidates with the conditions; compare against the go/no-go criteria in the charter and give a recommendation: Go, Go with conditions, or No-go, with reasons. Write docs/reviews/go-no-go.md and docs/reviews/remediation-plan.md using docs/reviews/templates/.

Write docs/reviews/reports/R15-synthesis.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```

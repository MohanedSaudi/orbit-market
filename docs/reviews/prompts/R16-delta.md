# R16-delta: Delta review of fixes
Reasoning: Medium. Run after each batch of fixes.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: only the commits since the previous review (git diff <previous-tag>..HEAD) and the findings listed here: <IDs>.
For each finding: verify the fix by reading the diff and running the relevant tests; mark Verified, Not fixed, or Partly fixed with evidence. Look for regressions and new problems in the touched files. Update the Status column of those rows in docs/reviews/findings-register.csv and write docs/reviews/reports/R16-delta-<date>.md.

Write docs/reviews/reports/R16-delta.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```

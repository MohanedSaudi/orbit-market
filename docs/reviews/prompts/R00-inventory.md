# R00-inventory: Inventory and build health
Reasoning: Medium. Gives the map every other review uses. Run first.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: the whole repository, shallow.
Do: (1) build a system map: projects, modules, hosts, tests, front end, deploy folders; compare with docs/spec/05-solution-tree.md and list missing or extra projects. (2) Report build, format, test and coverage results from the evidence folder; list failing or skipped tests. (3) List the 15 largest source files and the 15 least tested projects. (4) Compare the roadmap (docs/plans/reconciled-plan.md) with what exists: which tasks are really done, partly done or missing, with proof. (5) Repo hygiene: secrets, large files, dead code, TODO and FIXME counts, lock files.

Write docs/reviews/reports/R00-inventory.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```

# R10-tests: Test quality
Reasoning: Medium. Green tests are only useful if they can fail.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: all test projects.
Check: pyramid balance per module; coverage from the evidence folder against the gates (domain 90%, application 80%); assertions that can really fail (tests with no assertions, over-mocking, copies of production logic); negative and failure paths; concurrency tests that truly run in parallel; flaky or skipped tests; test isolation and data cleanup; contract tests for public APIs and events; architecture tests completeness. Sample 10 tests per core module. Suggest where mutation testing (Stryker.NET) should run first.

Write docs/reviews/reports/R10-tests.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```

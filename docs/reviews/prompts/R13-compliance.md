# R13-compliance: Privacy, compliance and audit
Reasoning: Medium. Prepare the questions for the lawyer and accountant.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: data and process.
Produce: a PII inventory (what, where stored, who can read, retention); encryption at rest and in transit; erasure and export flows (UserAnonymized handlers in every module); audit log coverage and tamper resistance for auth, admin and money actions; log redaction; PCI scope (no card data on our systems, SAQ-A assumptions); launch-market tax and invoicing decisions from ADR-0017 reflected in data (VAT fields frozen in PriceSnapshot); consent and notification preferences; data residency questions. Do not give legal advice; list the questions that need a professional.

Write docs/reviews/reports/R13-compliance.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```

# Review charter

## 1. Purpose
Give an independent, evidence-based opinion on whether Orbit Market is ready for production, and a prioritized list of what to fix. The review is a second opinion, not a certification.

## 2. Roles
| Role | Who | Responsibility |
|---|---|---|
| Review owner | You | Decides scope, accepts or rejects findings, signs the go/no-go |
| Reviewer | Claude Opus 5.5 (a different model from the author) | Finds problems, never fixes them |
| Fixer | Gemini 4 Neon or any agent, on branches | Fixes accepted findings through the normal task loop |
| External | Penetration tester, accountant, lawyer | Things a model cannot certify (see section 11) |

## 3. Reviewer rules (every review prompt includes these)
1. Read-only. The only files you may create or change are docs/reviews/reports/<ID>-*.md and new rows appended to docs/reviews/findings-register.csv.
2. Evidence first. Start from docs/reviews/evidence/<latest>/ (objective output of builds, tests, scans). Then read code in order of risk. Do not read the whole repository.
3. Never trust previous agent reports, comments or commit messages. Verify against code and by running commands.
4. Every finding needs evidence: file:line, command output, or a test you ran. If you cannot verify, label it "Unverified" and say what is needed.
5. Compare against the specification: docs/spec (and docs/spec-final if present), docs/adr, docs/plans/reconciled-plan.md.
6. Be specific and brief. No praise padding. List real strengths in one short section.
7. Allowed commands: git (read), dotnet build/test/format/list, pnpm nx test/lint, rg or grep. No network calls, no changes to configuration, no installs. Ask before anything else.
8. Stop after the report. End with: top 5 risks, what you could not verify, and what you need.

## 4. Severity
| Level | Meaning | Examples | Rule |
|---|---|---|---|
| Blocker (S0) | Data loss, wrong money, security breach, or the system cannot run safely | Double refund, auth bypass, lost events | No production traffic until fixed |
| Critical (S1) | Likely incident or serious weakness | No idempotency on a payment, missing authorization policy, no backup | Fix before launch, or a signed risk acceptance |
| Major (S2) | Real weakness with workaround | Missing index on a hot query, weak alert | Fix within 30 days of launch |
| Minor (S3) | Quality or maintainability | Naming, small duplication | Backlog |
| Info | Observation | Suggestion | None |

Confidence: High, Medium, Low. Verification: Ran, Read, Inferred.

## 5. Finding format
ID (area-number), Severity, Title, Evidence (file:line or command), Impact (what breaks, for whom), Recommendation (specific), Effort (S under 2 h, M under 1 day, L more), Confidence, Verification, Linked spec or story.

## 6. Token and cost discipline
One chat per review prompt. Run reviews in the order in README.md. Use the evidence folder and ripgrep to find places to read. Review high-risk areas with High reasoning and the rest with Medium.

## 7. Outputs
Reports in docs/reviews/reports. Findings in docs/reviews/findings-register.csv. Final decision in docs/reviews/go-no-go.md.

## 8. Go / no-go criteria
- Zero open Blockers. Zero open Criticals without a signed risk acceptance.
- Build, format, all tests and architecture tests green in CI on the release commit.
- Gate tests green: event round trip, concurrency (overselling, coupon cap, ad budget), checkout failure paths, ledger balance, security tests (reuse detection, immediate logout, step-up).
- Load test results meet the NFR targets, recorded.
- Backup restore drill completed and timed. Runbooks exist for the top 6 incidents.
- External penetration test done and Critical and High items closed.
- Legal and tax review done for the launch market (VAT, e-invoicing, payment provider terms).

## 9. Re-review
Each fix is verified by a delta review: only the changed files and the finding, using prompt R16.

## 10. Out of scope
Business strategy, pricing, marketing, and the design choices frozen in ADR-0017, unless they cause a defect.

## 11. What no model can certify
Penetration testing by a human specialist, legal and tax compliance, payment provider certification, real-world load and failover drills, and operational maturity of your team.

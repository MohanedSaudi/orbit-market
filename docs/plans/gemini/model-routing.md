# Orbit Market — AI Model Routing & Escalation Policy

Goal: maximize senior-developer leverage (28 h/sprint review budget) by matching task risk and reasoning depth to the right model tier—minimizing both token spend and costly review rework.

---

## 1. Model Tiers & Routing Matrix

| Tier | Intent | Route These Task Types Here | Why |
|---|---|---|---|
| **STRONG** | Deep reasoning, invariant design, subtle edge cases, security, money, concurrency | • Architecture spikes & ADRs (`ORB-001`)<br>• Core DDD aggregates & state machines (`OrderGroup`, `SubOrder`, `PaymentIntent`, `JournalEntry`, `StockItem`, `PricingEngine`, `AdWallet`, `AuctionEngine`, `PayoutBatch`)<br>• Concurrency SQL (`AtomicStockUpdater`, `AtomicCouponCounter`, `AtomicWalletDebit`, `FOR UPDATE SKIP LOCKED`, sharded buckets)<br>• Security & Auth plumbing (YARP BFF PKCE/cookies/CSRF/CSP, Redis revocation, step-up MFA, impersonation, webhook HMAC/inbox)<br>• In-house dispatcher, RabbitMQ outbox/inbox/retry/DLQ core<br>• Complex concurrency, security & financial Testcontainers suites<br>• Arabic FTS normalization & k6 performance tuning | A single subtle bug in money, stock concurrency, or auth costs hours of senior-dev debugging or causes production financial loss. `STRONG` pays for itself on the first avoided rework cycle. |
| **STANDARD** | Multi-file integration, vertical slices, well-patterned workflows, state-heavy UI | • Supporting module domains (`Vendors`, `Catalog`, `Fulfillment`)<br>• Application command/query handlers & cross-module integration event handlers<br>• External ACL adapters (Keycloak admin, Paymob/courier gateways, blob media)<br>• Vertical-slice modules (`Reviews`, `Notifications`, `Reporting`)<br>• Architecture test suites, Playwright E2E, CI/IaC workflows<br>• Angular auth/session libraries, checkout/cart state, faceted search UI, dashboard screens | Clear spec patterns exist; needs solid multi-file coherence and convention adherence without deep concurrency/financial proofs. |
| **CHEAP** | High-volume, low-ambiguity, pattern-following code with automated CI verification | • Minimal API endpoints & request/response records (wrapping existing handlers)<br>• Contracts DTOs & integration event record definitions<br>• FluentValidation validators for straightforward fields<br>• EF Core entity configurations & routine migrations<br>• Boilerplate unit test scaffolding & fixture builders<br>• Angular CRUD forms, admin/vendor data tables, Arabic/English i18n JSON files<br>• OpenAPI/AsyncAPI doc updates & routine Ops/Docs checklists | Compiler (`-warnaserror`), `dotnet format`, `Orbit.ArchitectureTests`, and ESLint catch mechanical errors instantly; review takes 10–15 min. |

---

## 2. Escalation Rule (Two-Strike Policy)

To prevent agents from burning context or producing brittle patches in loops, enforce a strict **2-attempt ceiling**:

```mermaid
flowchart LR
  A["Assign task at planned tier"] --> B{"Attempt 1 passes CI & review?"}
  B -->|"Yes"| DONE["Merge PR"]
  B -->|"No"| C["Provide targeted error/diff feedback (Attempt 2)"]
  C --> D{"Attempt 2 passes CI & review?"}
  D -->|"Yes"| DONE
  D -->|"No"| E{"Current tier?"}
  E -->|"CHEAP"| F["Escalate to STANDARD (fresh session)"]
  E -->|"STANDARD"| G["Escalate to STRONG (fresh session)"]
  E -->|"STRONG"| H["STOP: Escalate to Senior Dev (debug, split task, or write Spike)"]
```

### What Counts as a Failed Attempt
1. Build fails (`-warnaserror`), format fails, or `Orbit.ArchitectureTests` fails after agent declares completion.
2. Any required acceptance/unit/integration test fails or the agent weakens/deletes assertions to make tests pass.
3. Senior developer rejects the PR for violating invariants, security rules, or `Do not touch` boundaries.

### Rules on Escalation
- **Always start a fresh session** when escalating a tier; pass only the task card + the exact failure output (never carry over 20 turns of polluted trial-and-error context).
- **Never downgrade a `STRONG` task** to save tokens on money, concurrency, or security paths.
- **If `STRONG` fails twice:** STOP immediately. Either (a) the spec has an unresolved contradiction (`OPEN QUESTION`), (b) the task exceeds 1 session / 300 LOC and must be split, or (c) the senior dev writes the critical 50-line core (e.g., SQL concurrency query or BFF auth handler) by hand and hands tests/wiring back to `STANDARD`/`CHEAP`.
- **Retrospective feedback:** Log every escalation in the sprint retro; if a task category consistently escalates from `CHEAP` → `STANDARD`, permanently promote that category in Section 1.

---

## 3. Context & Prompt Hygiene per Tier

| Practice | CHEAP | STANDARD | STRONG |
|---|---|---|---|
| **Max spec/code files in `Read only`** | ≤2 files (1 reference example + module spec) | ≤3 files | ≤3 files (+ explicit ADR/flow diagram) |
| **Require TDD (tests before impl)** | Optional for pure DTOs/forms; required for validators | Required for handlers & slices | **Mandatory** — verify red test before green impl |
| **Human diff check focus** | Automated gates + policy attribute spot-check | Contracts, handler logic, queries, tests | Every line, SQL isolation/locks, failure/race paths |
| **Session timeout / LOC guardrail** | Stop & split if >200 LOC or >30 min | Stop & split if >300 LOC or >90 min | Stop & split if >300 LOC or >2 h |

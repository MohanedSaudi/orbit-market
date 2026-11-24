# Orbit Market — Working Agreements (1 Senior Dev + AI Coding Agents)

Operating manual for a solo senior .NET/Angular developer (20 h/week, 32 net h/sprint) supervising AI coding agents on a modular monolith.

---

## 1. Definition of Ready (DoR) & Definition of Done (DoD)

| Definition of Ready (before assigning to an agent) | Definition of Done (before merging to `main`) |
|---|---|
| Task card exists using the standard template (or backlog row + clear scope) | All Given/When/Then acceptance criteria automated and green |
| Traces to Story ID(s) or a specific spec section (`docs/spec/...`) | Tests written **first** for domain logic, concurrency, money, and security |
| Sized for **1 agent session** (~2 h execution, **≤300 changed LOC** excl. generated migrations/lockfiles) | `dotnet build -warnaserror`, `dotnet format --verify-no-changes`, `dotnet test` (fast + relevant Testcontainers) pass |
| Explicit `Read only` (≤3 files), `Create or change`, and `Do not touch` boundaries | `Orbit.ArchitectureTests` passes (layer direction, Contracts-only refs, sealed/internal, no banned libs) |
| Model tier assigned (`CHEAP` / `STANDARD` / `STRONG`) and dependencies merged | Frontend tasks pass `pnpm nx affected -t lint test build` and `pnpm nx format:check` |
| Any unresolved business rule marked `OPEN QUESTION` with approved default | Structured logs (no PII), OpenTelemetry trace spans, and RED/business metrics added for new paths |
| Security & privacy impact noted (policy name, store/resource ownership, PII fields) | OpenAPI / AsyncAPI contracts and ADR/spec docs updated if contracts or decisions changed |

---

## 2. Branching & PR Size Rules

- **Trunk-based development** (`01-architecture-rules.md`): short-lived feature branches off `main` named `<type>/<task-id>-<short-slug>` (e.g., `feat/orb-033-atomic-stock`, `fix/orb-045-late-auth`).
- **Commit convention:** Conventional Commits (`feat(inventory): ...`, `test(payments): ...`, `chore(ci): ...`).
- **Git ownership:** Agents **never** commit, push, merge, rebase, or switch branches. The senior developer reviews the diff, runs final checks, commits, and squash-merges via PR.
- **PR size cap:** Hard target **≤300 changed lines** of hand-authored code (excluding EF designer snapshots, `pnpm-lock.yaml`, and OpenAPI JSON). Any PR >400 LOC is split before review.
- **One task = one PR:** Never bundle unrelated refactors, formatting changes outside touched files, or multiple backlog IDs into one PR.

---

## 3. Risk-Tiered Review Rules (Protecting the 28 h/Sprint Dev Budget)

Agents generate code cheaply; senior developer review time is the scarce resource.

| Risk Tier | Applies To | Review Protocol | Max Review Time |
|---|---|---|---|
| **Tier 1 — Deep Line-by-Line** | Money/ledger, concurrency SQL, checkout saga, auth/BFF/Keycloak/Redis revocation, webhook signature verification, ad budget/wallet debits | Senior dev reads every line, checks SQL plans/locks, verifies negative/race tests fail when invariant is broken, inspects auth policies & IDOR boundaries. | 45–60 min |
| **Tier 2 — Contract & Behavior** | Application handlers, gateways, vertical slices, Dapper queries, integration tests, Angular state/auth libs | Verify Contracts/DTOs, authorization policy, FluentValidation, outbox/inbox usage, test assertions, and CI output. | 20–30 min |
| **Tier 3 — Gate-Assisted** | Simple CRUD endpoints, validators, EF entity configs, DTOs, Angular forms, i18n JSON, test scaffolding | Rely on CI (`-warnaserror`, arch tests, format, unit/lint tests) + quick spot-check of endpoint policy, naming, and RTL/AR keys. | 10–15 min |

**Hard review blockers (instant reject to agent):**
- `DateTime.UtcNow` instead of `TimeProvider`, missing `CancellationToken`, non-sealed public classes outside Contracts/Endpoints, string-interpolated SQL, throwing exceptions for business rule failures instead of `Result`/`Error`, missing endpoint authorization policy, or touching files outside `Create or change`.

---

## 4. Test Pyramid & Quality Targets

| Layer | Target / Scope | Tooling | When Run |
|---|---|---|---|
| **Domain Unit Tests** | **90%+ coverage** on Core modules (`Ordering`, `Inventory`, `Payments`, `Pricing`, `Ads`); pure, zero I/O, fast | xUnit v3 | Every local run & every PR |
| **Application / Handler Tests** | **80%+ coverage**; pipeline behaviors (validation, authz, idempotency, ProblemDetails) | xUnit v3 + fakes | Every local run & every PR |
| **Architecture Tests** | 100% enforcement of module boundaries, layer direction, Contracts-only refs, sealed/internal, banned libs | NetArchTest / ArchUnitNET | Every PR (blocking) |
| **Integration & Contract Tests** | Real PostgreSQL 18 (per-schema roles), RabbitMQ (outbox/inbox/DLQ), Redis, Keycloak 26; AsyncAPI/OpenAPI contract drift | Testcontainers | Every PR (blocking) |
| **Concurrency & Financial Tests** | 100 parallel stock reserves on 1 unit; 2,000 parallel coupon redemptions on cap 1,000; 50 parallel ad clicks on 1-click budget; double checkout; duplicate webhooks; ledger debits==credits | xUnit v3 + Testcontainers | Every PR touching Core modules |
| **Security Tests** | Immediate logout <5 s, refresh token reuse revocation, step-up 401, IDOR matrix across vendor stores, CSRF/Origin, anti-enumeration | xUnit v3 + Testcontainers | Sprint 1 + every auth/endpoint PR + Sprint 7 full suite |
| **Load & E2E Tests** | k6 (R1 baseline 1–2k RPS in Sprint 7; MENA peak 20k RPS burst + flash sales in Sprint 13); Playwright AR (RTL) + EN + WCAG 2.2 AA axe-core | k6, Playwright | Nightly on `main` & pre-release gates |

---

## 5. CI Gates (GitHub Actions)

All PRs to `main` must pass every required check (branch protection enabled in Sprint 0):

1. **Backend Build & Static Analysis:** `dotnet build -warnaserror` + `dotnet format --verify-no-changes` (zero analyzer warnings).
2. **Fast & Architecture Tests:** `dotnet test --filter "Category!=Integration"` (must complete in <90 s).
3. **Integration & Concurrency Tests:** `dotnet test --filter "Category=Integration"` with Testcontainers (Postgres, RabbitMQ, Redis, Keycloak).
4. **Frontend Affected Gate:** `pnpm nx affected -t lint test build` + `pnpm nx format:check` (enforces AR/EN translation key parity).
5. **Security & Supply Chain:** Secret scanning (Gitleaks), dependency vulnerability audit (`dotnet list package --vulnerable`, `pnpm audit`), container scan (Trivy), and CycloneDX SBOM generation on release tags.
6. **Migration Safety Check:** Verify no previously applied EF Core migration file was modified; check schema-per-module isolation.

---

## 6. WIP Limits & Cadence

- **WIP limit:** Maximum **2 active agent tasks in progress** at any time (1 `STRONG`/`STANDARD` critical-path task + 1 `CHEAP` parallel task such as DTOs/UI/tests), and **max 2 PRs awaiting review**. Never queue 5 unreviewed agent PRs—context drift causes merge conflicts and wasted rework.
- **Daily Rhythm (senior dev ~4 h/day, 5 days/week):**
  - First 30 min: review & merge completed agent PRs from prior session.
  - Next 2.5 h: write/refine next task cards, pair on `STRONG` design/concurrency/security work, run Testcontainers locally.
  - Last 1 h: kick off next bounded agent tasks, check CI/metrics/backlog hygiene.
- **Sprint Cadence (2 weeks):**
  - **Day 1 (1.5 h):** Sprint planning, finalize task cards, confirm `OPEN QUESTION` defaults.
  - **Day 5 (0.5 h):** Mid-sprint checkpoint (check burn-down, critical path, WIP stalls).
  - **Day 10 (2 h):** Working software demo (live on local Aspire/staging), release-gate checklist, and **Retrospective** (15 min: review which agent prompts/skills/model tiers failed, update `.agents/skills/` and `model-routing.md` for next sprint).

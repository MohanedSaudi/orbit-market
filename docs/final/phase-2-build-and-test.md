# Orbit Market — Phase 2: Build and Test Evidence (`docs/final/phase-2-build-and-test.md`)

- **Branch**: `release/final-review` (commit `55cc57e`)
- **Review phase**: Phase 2 — `BUILD AND TEST`
- **Host / Toolchain**: Windows 10 (`10.0.19045`, `win-x64`), `.NET SDK 10.0.404` (`MSBuild 18.9.15`, runtime `10.0.15`), `Node.js v26.13.1`, `pnpm 12.23.0`, `Docker 29.9.3` (client & server)
- **Code modification check**: `0` tracked application, migration, test, or configuration files modified (`git status -sb` shows only untracked `docs/final/`).

---

## 1. Executive Gate Summary

| Gate | Exact Command Executed | Exit Code | Wall Time | Real Result |
|---|---|---:|---:|---|
| **.NET Locked Restore** | `dotnet restore Orbit.slnx --locked-mode --force-evaluate` | `0` (`PASS`) | `28.73s` | **100 / 100** `.csproj` projects restored cleanly against `packages.lock.json` |
| **Web Frozen Install** | `pnpm.cmd --dir web/orbit-web install --frozen-lockfile` | `0` (`PASS`) | `2.51s` | Lockfile up to date; passes pnpm supply-chain check |
| **.NET Format Check** | `dotnet format Orbit.slnx --verify-no-changes --no-restore` | `0` (`PASS`) | `221.68s` | **0** formatting or `.editorconfig` violations across 100 projects |
| **.NET Clean Release Build** | `dotnet build Orbit.slnx -c Release -warnaserror --no-restore --no-incremental` | `0` (`PASS`) | `219.45s` (`03:38.74`) | **100 / 100** projects built from scratch; **0 Warning(s)**, **0 Error(s)** |
| **.NET Fast & Arch Tests (MTP CI cmd)** | `dotnet test --filter "Category!=Integration" --no-build -c Release --minimum-expected-tests 1` | `0` (`PASS`) | `187.61s` (`03:03.17`) | **1,498** passed, **0** failed, **0** skipped |
| **.NET Contract-Drift Gate (MTP CI cmd)** | `dotnet test tests/Orbit.Api.Tests/Orbit.Api.Tests.csproj --filter "OpenApiAndAsyncApiContractDriftTests" --no-build -c Release` | `0` (`PASS`) | `6.75s` (`04.76s`) | **2 / 2** passed (`openapi.json` & `asyncapi.yaml` match source) |
| **.NET Full Suite + Coverlet Coverage** | `dotnet vstest <39 Release DLLs> /TestAdapterPath:<coverlet 10.1.1> /Collect:"XPlat Code Coverage"` | `0` (`PASS`) | `39 / 39` green | **1,680** passed (**1,498** fast + **182** `Category=Integration` Testcontainers), **0** failed, **0** skipped; **82.39%** non-generated line coverage (**91.21%** Domain, **88.36%** Application) |
| **.NET MTP `--collect` Probe** | `dotnet test --project tests/Orbit.BuildingBlocks.Domain.Tests/... --collect:"XPlat Code Coverage"` | `5` (`FAIL`) | `2.98s` | Rejected by `Microsoft.Testing.Platform` (`Unknown option '--collect'`; `Microsoft.Testing.Extensions.CodeCoverage` not referenced — see Finding `P2-01`) |
| **Web Format Check (Clean Windows Clone)** | `pnpm.cmd --dir web/orbit-web nx format:check --all` | `1` (`FAIL`) | `15.09s` | **316** files flagged due to Windows Git `CRLF` checkout (`* text=auto`) vs Prettier 3 default `lf` (`prettier --check --end-of-line auto` passes `0` issues — see Finding `P2-03`) |
| **Web ESLint (All Projects)** | `pnpm.cmd --dir web/orbit-web nx run-many -t lint --all --skip-nx-cache` | `0` (`PASS`) | `57.20s` (`44.0s` Nx) | **8 / 8** projects passed (`0` errors) |
| **Web Vitest Unit Tests (All Projects)** | `pnpm.cmd --dir web/orbit-web nx run-many -t test --all --skip-nx-cache` | `0` (`PASS`) | `87.83s` (`81.0s` Nx) | **7 / 7** projects, **48** spec files, **178** tests passed, **0** failed, **0** skipped (`--coverage` unavailable without `@vitest/coverage-v8`) |
| **Web Production Builds (All Projects)** | `pnpm.cmd --dir web/orbit-web nx run-many -t build --configuration=production --all --skip-nx-cache` | `0` (`PASS`) | `44.33s` (`37.3s` Nx) | **7 / 7** projects built (`3` apps + `4` libs), **0** Angular budget warnings/errors |
| **Node PITR Drill & k6 Validation** | `node --test scripts/pitr-restore-drill.test.mjs`; `node tests/Load/k6/run.mjs --validate`; `node tests/Load/k6/peak-mena/run.mjs --validate` | `0` (`PASS`) | `<5s` | **12 / 12** PITR unit tests + **7 / 7** k6 load scripts (`3` R1 + `4` R2 Peak MENA) passed |
| **NuGet Vulnerability Audit** | `dotnet list Orbit.slnx package --vulnerable --include-transitive` | `0` (`PASS`) | `~115s` | **0** vulnerable direct or transitive NuGet packages across all **100** projects |
| **npm Production Audit (CI cmd)** | `pnpm.cmd --dir web/orbit-web audit --prod` (and `--prod --audit-level=high`) | `0` (`PASS`) | `~3s` | **0** vulnerabilities in runtime production dependencies |
| **npm Full Workspace Audit (`devDependencies`)** | `pnpm.cmd --dir web/orbit-web audit` | `1` (`FAIL`) | `~4s` | **17** advisories in build/dev tooling (**2 Critical**, **4 High**, **10 Moderate**, **1 Low**) masked by `--prod` in `web-ci.yml:54` (see Finding `P2-02`) |
| **Gitleaks Full-History Secret Scan** | `docker run --rm ... ghcr.io/gitleaks/gitleaks:latest git /repo --no-banner --redact` | `0` (`PASS`) | `104s` | **248** commits (`18.63 MB`) scanned; **0 leaks found** |

---

## 2. Clean-Clone Behavior Notes

1. **Deterministic Lockfiles**: Every `.NET` project (`100/100`) has an up-to-date `packages.lock.json` (`RestorePackagesWithLockFile=true` in `Directory.Build.props:11`, `CentralPackageTransitivePinningEnabled=true` in `Directory.Packages.props:5`), and `web/orbit-web/pnpm-lock.yaml` installs without modification under `--frozen-lockfile`.
2. **Windows Clean-Clone Friction**:
   - **Prettier / `.gitattributes` CRLF mismatch (`P2-03`)**: `.gitattributes:1-4` sets `* text=auto` and only pins `eol=lf` on `*.sh`. On Windows (`core.autocrlf=true`), `web/orbit-web/**` checks out with `CRLF`, causing `pnpm --dir web/orbit-web nx format:check --all` to fail (`exit 1`) on `316` files. Passing `--end-of-line auto` to Prettier passes (`exit 0`, `"All matched files use Prettier code style!"`), proving zero non-EOL drift.
   - **Windows PowerShell 5.1 shell syntax in `README.md:5`**: `README.md:5` chains commands with `&&` (`dotnet restore --locked-mode && dotnet format --verify-no-changes && dotnet build -warnaserror`), which fails to parse in Windows PowerShell 5.1 (works in `pwsh` 7+ and `bash`), and default Windows PowerShell execution policy blocks `pnpm.ps1` unless `pnpm.cmd` is invoked.
   - **Node version skew**: `.github/workflows/web-ci.yml:46` pins Node `24` while no `.nvmrc` / `engines` field exists in `web/orbit-web/package.json` (verified passing locally on Node `v26.13.1`).

---

## 3. Complete .NET Test Execution Results (All 39 Projects)

All **39** test projects in `Orbit.slnx` were executed unfiltered in `Release` configuration (including live Docker Testcontainers for PostgreSQL 18, RabbitMQ 4.0, Redis 7, and Keycloak 26.0):

| # | Test Project | Total | Passed | Failed | Skipped | Duration (s) | Notes |
|---:|---|---:|---:|---:|---:|---:|---|
| 1 | `Orbit.Modules.Ads.Application.Tests` | 88 | 88 | 0 | 0 | 76.05 | Unit & handler specs |
| 2 | `Orbit.Modules.Ads.Domain.Tests` | 54 | 54 | 0 | 0 | 22.65 | Wallet, campaign, auction & click invariants |
| 3 | `Orbit.Modules.Ads.IntegrationTests` | 5 | 5 | 0 | 0 | 35.97 | Testcontainers PostgreSQL concurrency/GiST |
| 4 | `Orbit.Modules.Catalog.Application.Tests` | 69 | 69 | 0 | 0 | 24.54 | Authoring, moderation, search, ads gateway |
| 5 | `Orbit.Modules.Catalog.Domain.Tests` | 26 | 26 | 0 | 0 | 7.58 | Categories, products, Arabic FTS normalizer |
| 6 | `Orbit.Modules.Catalog.IntegrationTests` | 7 | 7 | 0 | 0 | 109.40 | Testcontainers PostgreSQL 18 FTS + `pg_trgm` + Redis |
| 7 | `Orbit.Modules.Fulfillment.Application.Tests` | 48 | 48 | 0 | 0 | 30.08 | Shipments, returns, courier gateways/webhooks |
| 8 | `Orbit.Modules.Fulfillment.Domain.Tests` | 17 | 17 | 0 | 0 | 7.57 | Forward-only `Shipment` state machine |
| 9 | `Orbit.Modules.Fulfillment.IntegrationTests` | 2 | 2 | 0 | 0 | 32.16 | Testcontainers PostgreSQL + webhook inbox |
| 10 | `Orbit.Modules.Identity.Application.Tests` | 71 | 71 | 0 | 0 | 34.15 | Registration, sessions, roles, impersonation, PDPL |
| 11 | `Orbit.Modules.Identity.Domain.Tests` | 85 | 85 | 0 | 0 | 9.75 | UserProfile, Session, SecurityEvent invariants |
| 12 | `Orbit.Modules.Identity.IntegrationTests` | 10 | 10 | 0 | 0 | 229.50 | Testcontainers PostgreSQL + Redis + Keycloak 26.0 |
| 13 | `Orbit.Modules.Inventory.Application.Tests` | 61 | 61 | 0 | 0 | 28.40 | Reservations, TTL expiry, flash sales, returns |
| 14 | `Orbit.Modules.Inventory.Domain.Tests` | 32 | 32 | 0 | 0 | 9.28 | `StockItem`, `Reservation`, `BucketAllocator` |
| 15 | `Orbit.Modules.Inventory.IntegrationTests` | 9 | 9 | 0 | 0 | 50.96 | Testcontainers 100-buyer race on 1 unit & sharded buckets |
| 16 | `Orbit.Modules.Notifications.Tests` | 42 | 42 | 0 | 0 | 36.32 | Vertical slice: templates, SMTP/SES/SMS, retries, PDPL |
| 17 | `Orbit.Modules.Ordering.Application.Tests` | 71 | 71 | 0 | 0 | 26.09 | Cart, merge, checkout saga, cancel, returns |
| 18 | `Orbit.Modules.Ordering.Domain.Tests` | 45 | 45 | 0 | 0 | 8.05 | `Cart`, `OrderGroup`, `SubOrder`, `ReturnRequest` |
| 19 | `Orbit.Modules.Ordering.IntegrationTests` | 16 | 16 | 0 | 0 | 67.79 | Testcontainers double-checkout idempotency & partitioning |
| 20 | `Orbit.Modules.Payments.Application.Tests` | 1 | 1 | 0 | 0 | 12.88 | Outbox mapper unit test (handlers covered in IntegrationTests) |
| 21 | `Orbit.Modules.Payments.Domain.Tests` | 79 | 79 | 0 | 0 | 8.20 | Double-entry `JournalEntry`, escrow, commission, payouts, disputes |
| 22 | `Orbit.Modules.Payments.IntegrationTests` | 144 | 144 | 0 | 0 | 56.66 | Testcontainers ledger balance trigger, webhooks, payouts, recon |
| 23 | `Orbit.Modules.Pricing.Application.Tests` | 40 | 40 | 0 | 0 | 54.97 | PriceCart, promotions, coupons, campaigns |
| 24 | `Orbit.Modules.Pricing.Domain.Tests` | 71 | 71 | 0 | 0 | 3.39* | Specifications, discount strategies, stacking engine (*3.39s active test time; wall timer spanned host idle pause) |
| 25 | `Orbit.Modules.Pricing.IntegrationTests` | 6 | 6 | 0 | 0 | 275.37 | Testcontainers parallel capped coupon & promo budget |
| 26 | `Orbit.Modules.Reporting.Tests` | 33 | 33 | 0 | 0 | 67.63 | Vertical slice: dashboards, rebuild, trial balance, exporters |
| 27 | `Orbit.Modules.Reviews.IntegrationTests` | 2 | 2 | 0 | 0 | 49.91 | Testcontainers PostgreSQL verified-delivery & moderation |
| 28 | `Orbit.Modules.Reviews.Tests` | 16 | 16 | 0 | 0 | 43.67 | Vertical slice unit & PDPL anonymization specs |
| 29 | `Orbit.Modules.Vendors.Application.Tests` | 32 | 32 | 0 | 0 | 17.89 | Onboarding, staff, suspension, tiers, Pro plan |
| 30 | `Orbit.Modules.Vendors.Domain.Tests` | 41 | 41 | 0 | 0 | 8.42 | `VendorApplication`, `VendorStore`, tier calculator |
| 31 | `Orbit.Modules.Vendors.IntegrationTests` | 5 | 5 | 0 | 0 | 102.06 | Testcontainers PostgreSQL store & tier persistence |
| 32 | `Orbit.Api.Tests` | 36 | 36 | 0 | 0 | 127.53 | Health, DLQ replay, endpoint auth, OpenAPI/AsyncAPI drift |
| 33 | `Orbit.ArchitectureTests` | 14 | 14 | 0 | 0 | 40.22 | ArchUnitNET layer, module, visibility, schema, endpoint policies |
| 34 | `Orbit.Bff.Tests` | 34 | 34 | 0 | 0 | 33.97 | OIDC cookie, CSRF, CSP/headers, rate limits, refresh lock, YARP |
| 35 | `Orbit.BuildingBlocks.Application.Tests` | 88 | 88 | 0 | 0 | 10.00 | In-house dispatcher, pipeline behaviors, step-up policies |
| 36 | `Orbit.BuildingBlocks.Domain.Tests` | 52 | 52 | 0 | 0 | 6.42 | `Money`, `Currency` (2 & 3 decimals), `Result`, `AggregateRoot` |
| 37 | `Orbit.BuildingBlocks.Infrastructure.Tests` | 161 | 161 | 0 | 0 | 241.64 | Outbox/inbox, RabbitMQ retry/DLQ, idempotency, Hangfire, OTel/PII |
| 38 | `Orbit.EndToEnd.IntegrationTests` | 7 | 7 | 0 | 0 | 121.85 | Multi-vendor checkout → ship → capture → return → ledger E2E |
| 39 | `Orbit.SecurityTests` | 60 | 60 | 0 | 0 | 103.63 | Refresh reuse, <5s Redis revocation, step-up MFA, IDOR, CSRF, impersonation |
| **Total** | **39 projects** | **1,680** | **1,680** | **0** | **0** | — | **1,498** `Category!=Integration` + **182** `Category=Integration` |

---

## 4. .NET Code Coverage Results vs. NFR Targets

Coverage was collected across all **39** test assemblies using `coverlet.collector` `10.1.1` via `dotnet vstest` and union-merged by `(package, file, lineNumber)` across all runs. Both **non-generated** source (excluding `*/Migrations/*` and `*ModelSnapshot.cs`) and **raw** totals (including EF migrations) are reported below.

### 4.1 Aggregate Layer Summary (`docs/spec/00-overview.md:42` NFR: Domain `90%+`, Application `80%+`)

| Layer / Group | Non-Generated Line Coverage | Covered / Valid Lines | Branch Coverage | Covered / Valid Branches | Raw Line Coverage (incl. Migrations) | NFR Assessment |
|---|---:|---:|---:|---:|---:|---|
| **All Production Code (`src/*`)** | **82.39%** | `57,495 / 69,787` | **62.95%** | `11,970 / 19,015` | `82.86%` | — |
| **All Domain (`*.Domain`)** | **91.21%** | `11,389 / 12,486` | **75.47%** | `3,365 / 4,459` | `91.19%` | **MEETS `90%+` aggregate NFR** (`8/9` module Domains `>=92%`; `Pricing.Domain` `88.71%`, `BuildingBlocks.Domain` `62.12%`) |
| **All Application (`*.Application`)** | **88.36%** | `16,872 / 19,095` | **67.75%** | `3,813 / 5,628` | `85.82%` | **MEETS `80%+` aggregate NFR** (`9/9` module Applications `>=80.10%`; `BuildingBlocks.Application` `78.36%`) |
| **Vertical-Slice Modules (`Notifications`, `Reporting`, `Reviews`)** | **86.08%** | `4,661 / 5,415` | **59.93%** | `709 / 1,183` | `87.31%` | All 3 exceed `80%` (`81.59%`–`90.54%`) |
| **All Presentation (`*.Presentation`)** | **83.41%** | `3,228 / 3,870` | **55.67%** | `540 / 970` | `83.41%` | — |
| **All Contracts (`*.Contracts`)** | **86.20%** | `1,405 / 1,630` | N/A | `0 / 0` | `86.20%` | DTO/record constructors |
| **All Infrastructure (`*.Infrastructure`)** | **70.69%** | `16,336 / 23,108` | **48.80%** | `2,672 / 5,475` | `77.53%` | Module Infrastructures `71.12%`–`94.96%`; `BuildingBlocks.Infrastructure` `43.61%` |
| **Bootstrap Hosts (`Api`, `Bff`, `Worker`, `ServiceDefaults`)** | **86.16%** | `3,604 / 4,183` | **67.00%** | `871 / 1,300` | `84.63%` | `Api` `88.46%`, `Bff` `88.77%`, `Worker` `80.95%` |

### 4.2 Per-Assembly Coverage Breakdown

| Production Assembly | Non-Gen Line % | Lines (`Cov / Total`) | Branch % | Branches (`Cov / Total`) | Raw Line % | NFR Check (`Domain >=90%`, `App >=80%`) |
|---|---:|---:|---:|---:|---:|---|
| `Orbit.Api` | `88.46%` | `912 / 1,031` | `65.08%` | `259 / 398` | `88.36%` | Host |
| `Orbit.Bff` | `88.77%` | `1,581 / 1,781` | `67.82%` | `411 / 606` | `88.04%` | Host |
| `Orbit.Worker` | `80.95%` | `1,105 / 1,365` | `67.91%` | `201 / 296` | `76.84%` | Host |
| `Orbit.ServiceDefaults` | `100.00%` | `6 / 6` | N/A | `0 / 0` | `100.00%` | Host lib |
| `Orbit.BuildingBlocks.Domain` | `62.12%` | `628 / 1,011` | `47.79%` | `238 / 498` | `62.12%` | Below `90%` (shared base helpers/unused overloads) |
| `Orbit.BuildingBlocks.Application` | `78.36%` | `1,246 / 1,590` | `71.20%` | `440 / 618` | `74.63%` | `-1.64 pp` below `80%` |
| `Orbit.BuildingBlocks.Infrastructure` | `43.61%` | `3,785 / 8,680` | `35.54%` | `944 / 2,656` | `41.88%` | Infra |
| `Orbit.BuildingBlocks.Presentation` | `63.19%` | `115 / 182` | `51.72%` | `60 / 116` | `63.19%` | Presentation |
| `Orbit.Modules.Ads.Domain` | `94.21%` | `1,172 / 1,244` | `78.07%` | `267 / 342` | `94.21%` | **PASS (`>=90%`)** |
| `Orbit.Modules.Ads.Application` | `94.95%` | `1,128 / 1,188` | `72.16%` | `267 / 370` | `92.22%` | **PASS (`>=80%`)** |
| `Orbit.Modules.Ads.Infrastructure` | `93.79%` | `1,676 / 1,787` | `65.38%` | `255 / 390` | `94.40%` | Infra |
| `Orbit.Modules.Ads.Presentation` | `97.14%` | `442 / 455` | `61.73%` | `100 / 162` | `97.14%` | Presentation |
| `Orbit.Modules.Ads.Contracts` | `95.18%` | `158 / 166` | N/A | `0 / 0` | `95.18%` | Contracts |
| `Orbit.Modules.Catalog.Domain` | `92.47%` | `859 / 929` | `80.95%` | `255 / 315` | `92.08%` | **PASS (`>=90%`)** |
| `Orbit.Modules.Catalog.Application` | `89.00%` | `1,878 / 2,110` | `66.67%` | `410 / 615` | `88.78%` | **PASS (`>=80%`)** |
| `Orbit.Modules.Catalog.Infrastructure` | `77.84%` | `1,486 / 1,909` | `61.32%` | `363 / 592` | `89.37%` | Infra (includes unwired `BlobMediaStorage`) |
| `Orbit.Modules.Catalog.Presentation` | `96.12%` | `446 / 464` | `72.09%` | `62 / 86` | `96.12%` | Presentation |
| `Orbit.Modules.Catalog.Contracts` | `84.26%` | `91 / 108` | N/A | `0 / 0` | `84.26%` | Contracts |
| `Orbit.Modules.Fulfillment.Domain` | `92.09%` | `326 / 354` | `76.64%` | `105 / 137` | `92.09%` | **PASS (`>=90%`)** |
| `Orbit.Modules.Fulfillment.Application` | `88.55%` | `851 / 961` | `65.92%` | `147 / 223` | `86.56%` | **PASS (`>=80%`)** |
| `Orbit.Modules.Fulfillment.Infrastructure` | `84.62%` | `792 / 936` | `61.80%` | `165 / 267` | `88.07%` | Infra |
| `Orbit.Modules.Fulfillment.Presentation` | `94.17%` | `194 / 206` | `62.50%` | `40 / 64` | `94.17%` | Presentation |
| `Orbit.Modules.Fulfillment.Contracts` | `45.24%` | `38 / 84` | N/A | `0 / 0` | `45.24%` | Contracts |
| `Orbit.Modules.Identity.Domain` | `96.95%` | `700 / 722` | `91.35%` | `264 / 289` | `96.95%` | **PASS (`>=90%`)** |
| `Orbit.Modules.Identity.Application` | `93.11%` | `1,850 / 1,987` | `66.11%` | `279 / 422` | `92.28%` | **PASS (`>=80%`)** |
| `Orbit.Modules.Identity.Infrastructure` | `72.15%` | `987 / 1,368` | `50.61%` | `206 / 407` | `85.21%` | Infra |
| `Orbit.Modules.Identity.Presentation` | `86.49%` | `384 / 444` | `48.53%` | `33 / 68` | `86.49%` | Presentation |
| `Orbit.Modules.Identity.Contracts` | `83.51%` | `81 / 97` | N/A | `0 / 0` | `83.51%` | Contracts |
| `Orbit.Modules.Inventory.Domain` | `96.52%` | `999 / 1,035` | `88.37%` | `190 / 215` | `96.52%` | **PASS (`>=90%`)** |
| `Orbit.Modules.Inventory.Application` | `93.32%` | `1,411 / 1,512` | `71.70%` | `304 / 424` | `91.63%` | **PASS (`>=80%`)** |
| `Orbit.Modules.Inventory.Infrastructure` | `92.45%` | `1,507 / 1,630` | `71.43%` | `170 / 238` | `96.64%` | Infra |
| `Orbit.Modules.Inventory.Presentation` | `85.47%` | `147 / 172` | `40.00%` | `12 / 30` | `85.47%` | Presentation |
| `Orbit.Modules.Inventory.Contracts` | `80.45%` | `144 / 179` | N/A | `0 / 0` | `80.45%` | Contracts |
| `Orbit.Modules.Ordering.Domain` | `97.44%` | `1,637 / 1,680` | `86.33%` | `423 / 490` | `97.44%` | **PASS (`>=90%`)** |
| `Orbit.Modules.Ordering.Application` | `90.33%` | `2,092 / 2,316` | `70.77%` | `518 / 732` | `86.89%` | **PASS (`>=80%`)** |
| `Orbit.Modules.Ordering.Infrastructure` | `94.96%` | `1,564 / 1,647` | `60.53%` | `115 / 190` | `93.85%` | Infra |
| `Orbit.Modules.Ordering.Presentation` | `90.21%` | `470 / 521` | `56.71%` | `93 / 164` | `90.21%` | Presentation |
| `Orbit.Modules.Ordering.Contracts` | `95.65%` | `198 / 207` | N/A | `0 / 0` | `95.65%` | Contracts |
| `Orbit.Modules.Payments.Domain` | `95.19%` | `2,178 / 2,288` | `77.48%` | `609 / 786` | `95.19%` | **PASS (`>=90%`)** |
| `Orbit.Modules.Payments.Application` | `86.63%` | `3,538 / 4,084` | `67.51%` | `881 / 1,305` | `81.44%` | **PASS (`>=80%`)** |
| `Orbit.Modules.Payments.Infrastructure` | `91.85%` | `2,737 / 2,980` | `64.81%` | `291 / 449` | `92.22%` | Infra |
| `Orbit.Modules.Payments.Presentation` | `69.17%` | `377 / 545` | `43.04%` | `68 / 158` | `69.17%` | Presentation |
| `Orbit.Modules.Payments.Contracts` | `81.97%` | `300 / 366` | N/A | `0 / 0` | `81.97%` | Contracts |
| `Orbit.Modules.Pricing.Domain` | `88.71%` | `2,161 / 2,436` | `73.58%` | `791 / 1,075` | `88.71%` | **`-1.29 pp` below `90%`** |
| `Orbit.Modules.Pricing.Application` | `80.10%` | `1,699 / 2,121` | `59.42%` | `369 / 621` | `79.64%` | **PASS (`>=80%`)** |
| `Orbit.Modules.Pricing.Infrastructure` | `89.84%` | `1,238 / 1,378` | `61.98%` | `119 / 192` | `92.17%` | Infra |
| `Orbit.Modules.Pricing.Presentation` | `56.73%` | `274 / 483` | `46.15%` | `24 / 52` | `56.73%` | Presentation |
| `Orbit.Modules.Pricing.Contracts` | `94.49%` | `223 / 236` | N/A | `0 / 0` | `94.49%` | Contracts |
| `Orbit.Modules.Vendors.Domain` | `92.63%` | `729 / 787` | `71.47%` | `223 / 312` | `92.63%` | **PASS (`>=90%`)** |
| `Orbit.Modules.Vendors.Application` | `96.17%` | `1,179 / 1,226` | `66.44%` | `198 / 298` | `95.68%` | **PASS (`>=80%`)** |
| `Orbit.Modules.Vendors.Infrastructure` | `71.12%` | `564 / 793` | `46.81%` | `44 / 94` | `91.32%` | Infra |
| `Orbit.Modules.Vendors.Presentation` | `95.23%` | `379 / 398` | `68.57%` | `48 / 70` | `95.23%` | Presentation |
| `Orbit.Modules.Vendors.Contracts` | `90.38%` | `141 / 156` | N/A | `0 / 0` | `90.38%` | Contracts |
| `Orbit.Modules.Notifications` | `90.54%` | `1,714 / 1,893` | `60.72%` | `235 / 387` | `90.66%` | **PASS (`>=80%` slice)** |
| `Orbit.Modules.Reporting` | `81.59%` | `2,025 / 2,482` | `60.71%` | `357 / 588` | `83.49%` | **PASS (`>=80%` slice)** |
| `Orbit.Modules.Reviews` | `88.65%` | `922 / 1,040` | `56.25%` | `117 / 208` | `90.02%` | **PASS (`>=80%` slice)** |
| `Orbit.Modules.Reviews.Contracts` | `100.00%` | `31 / 31` | N/A | `0 / 0` | `100.00%` | Contracts |

---

## 5. Web Workspace Lint, Unit Tests & Production Build Metrics

### 5.1 Lint & Vitest Unit Test Breakdown (`web/orbit-web`)

| Project | Kind | ESLint (`nx lint`) | Vitest Spec Files | Vitest Tests Passed | Failed | Skipped | Production Build (`nx build --configuration=production`) |
|---|---|---|---:|---:|---:|---:|---|
| `storefront` | Angular app | `PASS` | 19 | 59 | 0 | 0 | `PASS` (`17` files, `531.56 KB` raw; `main-T7EP3CY6.js = 291.08 KB`, `chunk-Dtz0VA6a.js = 83.32 KB`, `chunk-BkvnJGZ3.js = 49.93 KB`) |
| `vendor-portal` | Angular app | `PASS` | 12 | 50 | 0 | 0 | `PASS` (`20` files, `554.83 KB` raw; `main-FGJLXHMB.js = 277.74 KB`, `chunk-D0TbrqG8.js = 50.86 KB`, `chunk-CrtAKVIT.js = 48.84 KB`) |
| `admin-portal` | Angular app | `PASS` | 6 | 25 | 0 | 0 | `PASS` (`13` files, `382.25 KB` raw; `main-ESX2PUHG.js = 283.25 KB`, `chunk-DrjbRjWV.js = 26.11 KB`, `chunk-C4kif7w8.js = 23.31 KB`) |
| `shared-data-access` | Buildable lib | `PASS` | 6 | 27 | 0 | 0 | `PASS` (`ng-packagr` production bundle) |
| `shared-auth` | Buildable lib | `PASS` | 2 | 11 | 0 | 0 | `PASS` (`ng-packagr` production bundle) |
| `shared-i18n` | Buildable lib | `PASS` | 2 | 5 | 0 | 0 | `PASS` (`ng-packagr` production bundle) |
| `shared-ui` | Buildable lib | `PASS` | 1 | 1 | 0 | 0 | `PASS` (`ng-packagr` production bundle) |
| `e2e` | Playwright suite | `PASS` | *(Playwright E2E — Phase 4)* | — | — | — | N/A |
| **Total** | **8 projects** | **8 / 8 `PASS`** | **48** | **178** | **0** | **0** | **7 / 7 `PASS` (0 budget warnings/errors)** |

---

## 6. Dependency Vulnerability & Secret Scan Details

### 6.1 .NET NuGet (`dotnet list Orbit.slnx package --vulnerable --include-transitive`)
- **Result**: **0 vulnerable packages** across all **100** projects (`exit 0`).
- Central transitive pins in `Directory.Packages.props:23,55` (`Microsoft.Bcl.Cryptography` `10.0.16` for `GHSA-jhxf-6qff-p2jg` and `YamlDotNet` `18.1.2` for `GHSA-r5w3-c3gf-w53h`) are active and verified.

### 6.2 Web npm / pnpm (`web/orbit-web`)
- **Runtime production dependencies (`pnpm.cmd --dir web/orbit-web audit --prod`)**: **0 vulnerabilities** (`exit 0`) across `@angular/*` `~22.2.0` and `rxjs` `~7.8.0`.
- **Full workspace including `devDependencies` (`pnpm.cmd --dir web/orbit-web audit`)**: **17 vulnerabilities** (`exit 1`: **2 Critical**, **4 High**, **10 Moderate**, **1 Low**) across 6 transitive build/dev/lint packages:

| Severity | Package | Vulnerable Range | Patched Version | Advisory ID | Transitive Paths | Summary |
|---|---|---|---|---|---:|---|
| **Critical** | `vite` | `>=8.3.0 <8.3.7` | `>=8.3.7` | `GHSA-p4f5-76q4-ffq7` | 10 (`vitest`, `@angular/build`) | Network-exposed development server permits remote code execution |
| **Critical** | `cross-spawn` | `>=7.0.0 <7.1.0` | `>=7.1.0` | `GHSA-ghv9-86vm-4v8m` | 70 (`eslint`, `@nx/eslint`) | Command injection on Windows when spawning batch files |
| **High** | `cross-spawn` | `>=7.0.0 <7.1.1` | `>=7.1.1` | `GHSA-w3gc-668g-rf8f` | 70 (`eslint`, `@nx/eslint`) | Command injection on Windows when command is not a plain program name or path |
| **High** | `cross-spawn` | `>=7.0.4 <7.1.0` | `>=7.1.0` | `GHSA-m6qr-m48x-3xhh` | 70 (`eslint`, `@nx/eslint`) | Argument injection on Windows via backslashes before a double quote |
| **High** | `domutils` | `>=1.3.0 <=4.0.2` | `>=4.1.0` | `GHSA-42h4-gpjh-8xhf` | 4 (`@angular/build > beasties`) | Excessive CPU use in `removeSubsets()` on deeply nested/wide documents |
| **High** | `domutils` | `>=2.8.0 <=4.0.2` | `>=4.1.0` | `GHSA-67qx-9g9r-35qr` | 4 (`@angular/build > beasties`) | Nested feed items multiply media objects in `getFeed()` |
| **Moderate** | `domutils` | `<=4.0.2` | `>=4.1.0` | `GHSA-qx47-vpjg-465w`, `GHSA-f3vc-4w2g-4762`, `GHSA-5pwf-qwq7-cwxj`, `GHSA-pvqx-4ghw-x6gp` | 4 each (`@angular/build > beasties`) | Quadratic time & call-stack overflow on deeply nested HTML documents (4 advisories) |
| **Moderate** | `css-what` | `<8.1.0` | `>=8.1.0` | `GHSA-4x64-245j-54h4`, `GHSA-2xp8-p559-r942`, `GHSA-9j36-46c5-8qff` | 4 each (`@angular/build > beasties`) | Raw CSS structural delimiter re-emission & call-stack overflow on nested selectors (3 advisories) |
| **Moderate** | `minimatch` | `>=7.0.0 <=11.0.7` | `>=11.0.8` | `GHSA-g3hv-75wg-m249`, `GHSA-c859-jr93-m5j4` | 51 each (`@nx/devkit`, `nx`) | Globparts DoS amplification & `minimatch.escape()` matching mismatch (2 advisories) |
| **Moderate** | `semver` | `>=7.0.0 <7.8.6` | `>=7.8.6` | `GHSA-rfgr-cjwv-66j6` | 34 (`nx`, `@nx/devkit`) | Regular Expression Denial of Service (ReDoS) in range parsing |
| **Low** | `minimatch` | `>=11.0.6 <=11.0.9` | `>=11.0.10` | `GHSA-3924-r96c-gp9w` | 30 (`@typescript-eslint/typescript-estree`) | Proto key bypasses cache-key weighting in shared matcher cache |

### 6.3 Gitleaks Secret Scan
- **Command**: `docker run --rm -e GIT_CONFIG_COUNT=1 -e GIT_CONFIG_KEY_0=safe.directory -e GIT_CONFIG_VALUE_0=/repo -v "${PWD}:/repo:ro" ghcr.io/gitleaks/gitleaks:latest git /repo --no-banner --redact`
- **Result**: `248 commits scanned` (`~18.63 MB`) in `1m 44s` — **`no leaks found`** (`exit 0`).

---

## 7. Complete Skipped Tests Inventory

| Suite | Total Tests | Skipped at Build/Unit Gate | Conditional Skips in Source | Exact File & Line | Reason / Condition |
|---|---:|---:|---:|---|---|
| **.NET xUnit v3** (`39` projects) | `1,680` | **0** | **0** | None (`0` `Skip=`, `SkipWhen`, `SkipUnless`, `Assert.Skip`) | Every `.NET` unit, architecture, security, and Testcontainers test ran |
| **Angular Vitest** (`7` projects, `48` files) | `178` | **0** | **0** | None (`0` `it.skip`, `describe.skip`, `xit`, `xdescribe`) | Every Angular unit test ran |
| **Node `node:test`** (`scripts/pitr-restore-drill.test.mjs`) | `12` | **0** | **0** | None | Every PITR drill test ran |
| **Playwright E2E** (`web/orbit-web/e2e`, executed in Phase 4) | *(Phase 4)* | N/A | **3** `test.skip(...)` (+ 1 conditional early `return`) | `web/orbit-web/e2e/src/bilingual-checkout.spec.ts:49` | Skips authenticated buyer checkout when `E2E_BUYER_EMAIL` / `E2E_BUYER_PASSWORD` env vars are unset |
| 〃 | 〃 | N/A | 〃 | `web/orbit-web/e2e/src/vendor-fulfillment.spec.ts:32` | Skips authenticated vendor publish & fulfillment when `E2E_VENDOR_EMAIL` / `E2E_VENDOR_PASSWORD` env vars are unset |
| 〃 | 〃 | N/A | 〃 | `web/orbit-web/e2e/src/vendor-fulfillment.spec.ts:71` | Skips authenticated `/finance` check when `E2E_ADMIN_EMAIL` / `E2E_ADMIN_PASSWORD` env vars are unset |
| 〃 | 〃 | N/A | *(early return)* | `web/orbit-web/e2e/r2/r2-regression.spec.ts:105` | `if (s.live && !app) return;` exits second-officer payout approval step when running against a live stack without `E2E_FINANCE_APPROVER_*` |

---

## 8. Phase 2 Findings

1. **`[Major]` `P2-02` — 17 unpatched `devDependencies` vulnerabilities (2 Critical, 4 High) masked by `--prod` in `web-ci.yml`**:
   - **Evidence**: `pnpm.cmd --dir web/orbit-web audit` exited `1` with `2 Critical` (`vite <8.3.7` `GHSA-p4f5-76q4-ffq7` dev-server RCE; `cross-spawn <7.1.0` `GHSA-ghv9-86vm-4v8m` Windows command injection), `4 High` (`cross-spawn` `GHSA-w3gc-668g-rf8f` & `GHSA-m6qr-m48x-3xhh`; `domutils <=4.0.2` `GHSA-42h4-gpjh-8xhf` & `GHSA-67qx-9g9r-35qr` via `@angular/build > beasties`), `10 Moderate`, and `1 Low`. `.github/workflows/web-ci.yml:54` runs `pnpm audit --prod --audit-level=high`, which ignores `devDependencies` even though `@angular/build` (`beasties`) executes during production bundle compilation/SSR critical-CSS inlining and `vite` / `eslint` (`cross-spawn`) run on developer and CI machines.
   - **Recommended fix**: Add `pnpm.overrides` in `web/orbit-web/package.json` (`vite >=8.3.7`, `cross-spawn >=7.1.1`, `domutils >=4.1.0`, `css-what >=8.1.0`, `minimatch >=11.0.10`, `semver >=7.8.6`), regenerate `pnpm-lock.yaml`, and audit full workspace dependencies at `--audit-level=high` in `web-ci.yml`.
2. **`[Minor]` `P2-01` — Code coverage is neither runnable via `dotnet test` (MTP vs. VSTest `coverlet.collector` mismatch) nor enforced in CI; two assemblies fall slightly below per-project NFR thresholds**:
   - **Evidence**: `global.json:6-8` configures `"runner": "Microsoft.Testing.Platform"`, while all 39 test `.csproj` files reference VSTest `coverlet.collector` (`10.1.1`) without `Microsoft.Testing.Extensions.CodeCoverage`. Running `dotnet test --collect:"XPlat Code Coverage"` fails with MTP exit code `5` (`Unknown option '--collect'`), `web/orbit-web/package.json` lacks `@vitest/coverage-v8` (`nx test --coverage` exits `1`), and neither `.github/workflows/ci.yml` nor `.github/workflows/web-ci.yml` collects or enforces code coverage. When collected via `dotnet vstest`, aggregate Domain (`91.21%`) and aggregate Application (`88.36%`) exceed the `90%` / `80%` NFR (`docs/spec/00-overview.md:42`), but `Orbit.Modules.Pricing.Domain` (`88.71%`, `-1.29 pp`), `Orbit.BuildingBlocks.Domain` (`62.12%`), and `Orbit.BuildingBlocks.Application` (`78.36%`, `-1.64 pp`) are below individual thresholds.
   - **Recommended fix**: Reference `Microsoft.Testing.Extensions.CodeCoverage` (or switch runner configuration) and add a CI coverage gate; add `@vitest/coverage-v8` for Angular unit specs; add unit tests covering remaining `Pricing.Domain` and `BuildingBlocks` branches.
3. **`[Minor]` `P2-03` — Clean Windows clone fails `pnpm nx format:check --all` on 316 files due to `.gitattributes` CRLF checkout vs. Prettier `lf` default**:
   - **Evidence**: `pnpm.cmd --dir web/orbit-web nx format:check --all` exited `1` listing `316` files, whereas `prettier --check ... --end-of-line auto` exited `0` (`All matched files use Prettier code style!`). `.gitattributes:1-4` sets `* text=auto` without `eol=lf` rules for web/source files, and `web/orbit-web/.prettierrc:1-3` omits `"endOfLine": "auto"`. Additionally, `README.md:5` uses `&&` chaining that fails in Windows PowerShell 5.1.
   - **Recommended fix**: Pin `*.ts`, `*.html`, `*.css`, `*.json`, `*.mjs`, `*.md`, `*.yml` to `text eol=lf` in `.gitattributes` (or set `"endOfLine": "lf"` + `.gitattributes` normalization / `"endOfLine": "auto"` in `web/orbit-web/.prettierrc`).

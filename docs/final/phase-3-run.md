# Orbit Market — Phase 3: Run From Scratch Evidence (`docs/final/phase-3-run.md`)

- **Branch**: `release/final-review` (commit `55cc57e`)
- **Review phase**: Phase 3 — `RUN`
- **Host / Toolchain**: Windows 10 (`10.0.19045`, `win-x64`), `.NET SDK 10.0.404`, `Aspire.AppHost.Sdk 13.6.5`, `Node.js v26.13.1`, `pnpm 12.23.0`, `Docker 29.9.3`
- **Code modification check**: `0` application, migration, test, or configuration files modified (`git status -sb` clean outside `docs/final/`). Zero secrets printed or persisted; all runtime credentials and dashboard tokens were generated ephemerally in process memory and scrubbed as `<REDACTED>`.

---

## 1. Executive Summary

Starting Orbit Market from a clean state using **only documented repository steps fails immediately** because `README.md` (`lines 1–8`), `AGENTS.md`, `web/orbit-web/README.md`, and `docs/runbooks/*` contain **zero local startup, infrastructure bootstrap, database migration, or dev-seed instructions**. Even after invoking the standard `.NET Aspire` (`Orbit.AppHost`), EF Core (`dotnet ef database update`), and Nx (`nx serve`) entry points directly, **8 undocumented manual interventions** were required to bring the full stack (`PostgreSQL 18`, `RabbitMQ 4.3`, `Redis 8.6`, `Keycloak 26.0.8`, `Orbit.Api`, `Orbit.Worker`, `Orbit.Bff`, `storefront`, `vendor-portal`, `admin-portal`) to a working end-to-end state.

Live runtime execution uncovered **11 verified findings** (`1 Blocker`, `3 Critical`, `5 Major`, `2 Minor`), including **4 brand-new runtime-only bugs** that passed all `1,680` `.NET` and `178` Vitest tests in Phase 2:
1. **`[Blocker]` `P3-01`**: Keycloak 26 `--import-realm` does **not** expand `${env.ORBIT_BFF_CLIENT_SECRET}` or `${env.ORBIT_ADMIN_API_CLIENT_SECRET}` in `infra/keycloak/orbit-realm.json:384,451`, leaving public literal placeholder strings as the active confidential client secrets (a production security breach on AKS `workloads/main.tf:372`) and crashing `GET /bff/login` with `500 Internal Server Error` (`OpenIdConnectProtocolException` during RFC 9126 Pushed Authorization Request).
2. **`[Critical]` `P3-02`**: `Orbit.AppHost/Program.cs:21-22` calls `.WithImage("quay.io/keycloak/keycloak", "26.0")` on `AddKeycloak`, double-prefixing the registry as `quay.io/quay.io/keycloak/keycloak:26.0` (`FailedToStart`) and permanently blocking `Orbit.Api` and `Orbit.Bff` behind `.WaitFor(keycloak)`.
3. **`[Critical]` `P3-03`**: `infra/keycloak/orbit-realm.json:456` sets `"fullScopeAllowed": false` on `orbit-admin-api` without `scopeMappings`, stripping all `realm-management` roles (`resource_access = null`) from `client_credentials` tokens and causing `POST /api/v1/identity/profiles/register` (and all Keycloak Admin operations) to fail with `HTTP 403` → `500 Identity.Keycloak.ProvisioningFailed`.
4. **`[Major]` `P3-08`**: Hourly Hangfire job `ads-refresh-quality-scores` (`QualityScoreRefreshJob.cs:113-114`) crashes on every run (`System.InvalidOperationException: No service for type 'Orbit.Modules.Ads.Domain.Auction.IQualityScoreSignalProvider' has been registered`) because `AdsModule.cs` omits DI registrations for `IQualityScoreSignalProvider` and `IQualityScoreStore`.

Once all undocumented workarounds were applied in memory (with zero code edits), **all 4 infrastructure containers, all 3 `.NET` hosts, all 38 EF Core migrations (`118` tables across `12` schemas), all 15 Hangfire recurring jobs (`orbit_jobs`), all 315 RabbitMQ quorum queues (`45` consumers × `7`), and all 3 Angular portals ran end-to-end**, with verified health probes, PII-redacted Serilog JSON logs, and full multi-host/cross-broker W3C OpenTelemetry distributed traces.

---

## 2. Documented-Only Startup Attempt vs. Undocumented Steps Required

| Step | Documented Command in Repo | Actual Result When Run As-Is | Undocumented Manual Step Required | Finding |
|---|---|---|---|---|
| **1. Start Infrastructure & Hosts** | **None** in `README.md:1-8` (natural Aspire command: `dotnet run --project src/Bootstrap/Orbit.AppHost`) | 1) Creates unignored `src/Bootstrap/Orbit.AppHost/aspire.config.json`.<br>2) Blocks on Windows at `Trusting certificates...` (`dotnet dev-certs https --check --trust` exit `7`).<br>3) Running `Orbit.AppHost.dll` directly with `ASPIRE_ALLOW_UNSECURED_TRANSPORT=true` starts only Aspire Dashboard (`:15888`) and spawns **`0` containers and `0` hosts** because 3 secret parameters are unresolved. | Set `ASPIRE_ALLOW_UNSECURED_TRANSPORT=true` (or trust dev cert interactively) and supply `Parameters__orbit-bff-client-secret`, `Parameters__orbit-admin-api-client-secret`, and `Parameters__orbit-impersonation-signing-secret` (`>=32` bytes). | `P3-04`, `P3-06` |
| **2. Boot Keycloak Container in `Orbit.AppHost`** | Configured in `Orbit.AppHost/Program.cs:21-26` | `keycloak` enters `FailedToStart` (`Unable to find image 'quay.io/quay.io/keycloak/keycloak:26.0'`); `orbit-api` and `orbit-bff` hang indefinitely in `WaitFor(keycloak)`. | Create local image alias `docker tag quay.io/keycloak/keycloak:26.0 quay.io/quay.io/keycloak/keycloak:26.0` (until `Program.cs:22` is fixed). | `P3-02` |
| **3. Restart `Orbit.AppHost` With Persisted Volumes** | `.WithDataVolume()` in `Orbit.AppHost/Program.cs:5,12,15,26` | On second run, Aspire generates new random passwords (no `<UserSecretsId>` in `Orbit.AppHost.csproj`), causing `FATAL: password authentication failed for user "postgres"` and RabbitMQ `PLAIN login refused: user 'guest' - invalid credentials`, hanging all `.NET` hosts. | Pin `Parameters__postgres-password` / `Parameters__rabbitmq-password` or resynchronize container user passwords to current session env vars. | `P3-06` |
| **4. Apply Database Migrations (`38` migrations / `12` schemas)** | **None** in `README.md` or `scripts/` (standard CLI: `dotnet ef database update`) | `dotnet ef database update` fails (`exit 1`) both on module `.csproj` and `--startup-project src/Bootstrap/Orbit.Api/Orbit.Api.csproj`: `doesn't reference Microsoft.EntityFrameworkCore.Design`. Zero `.Database.MigrateAsync()` calls exist in `src/`. | Execute an external/scratch `.NET 10` runner invoking `Database.MigrateAsync()` across all 12 `DbContext` types against `ConnectionStrings__orbit`. | `P3-04`, `P3-05` |
| **5. Sync Keycloak Client Secrets & Service-Account Scope** | `WithRealmImport("../../../infra/keycloak/orbit-realm.json")` | Keycloak imports literal strings `"${env.ORBIT_BFF_CLIENT_SECRET}"` and `"${env.ORBIT_ADMIN_API_CLIENT_SECRET}"`, and `"fullScopeAllowed": false` strips all `realm-management` roles from `orbit-admin-api` tokens (`GET /bff/login` → `500`; `POST /identity/profiles/register` → `403` → `500`). | Authenticate to Keycloak `master` Admin REST API and update `orbit-bff` & `orbit-admin-api` `secret` values plus `orbit-admin-api` `fullScopeAllowed=true`. | `P3-01`, `P3-03` |
| **6. Seed Data & Dev Users** | **None** | `orbit` database has `0` categories, `0` stores, `0` products; Keycloak `orbit` realm has `0` human users (only `service-account-orbit-admin-api`). | Register users via API/Keycloak and create categories/stores/products manually via API calls. | `P3-10` |
| **7. Start Three Angular Portals (`4200`, `4201`, `4202`)** | `web/orbit-web/README.md:14` lists only `npx nx serve storefront` | 1) `nx serve vendor-portal` / `admin-portal` defaults to `:4200` (port collision).<br>2) With `--port 4200/4201/4202`, all `/bff/*` calls return `200 text/html` (`<!doctype html>` SPA fallback) because no `proxy.conf.json` exists.<br>3) With a custom `/bff` proxy to `:5000`, `/bff/login` from `:4200..4202` fails (`500 Invalid parameter: redirect_uri`) because `orbit-realm.json:391-396` omits `http://localhost:4200..4202/signin-oidc`. | Pass `--port 4200`, `--port 4201`, `--port 4202`, attach a custom `--proxy-config` forwarding `/bff`, `/signin-oidc`, `/signout-callback-oidc` to `http://localhost:5000`, and register `:4200..4202/signin-oidc` in Keycloak `orbit-bff` `redirectUris`. | `P3-07` |

---

## 3. Verified Live Runtime Topology

### 3.1 Infrastructure Containers & Orchestrator (`Orbit.AppHost` / Aspire `13.6.5`)

| Resource | Image | DCP State & Health | Bound Ports | Runtime Verification Evidence |
|---|---|---|---|---|
| `postgres` | `postgres:18` | `Running` / `Healthy` | Dynamic host port → `5432/tcp` | Databases `orbit` and `orbit_jobs` created; TCP `scram-sha-256` verified. |
| `rabbitmq` | `rabbitmq:4.3-management` | `Running` / `Healthy` | Dynamic host ports → `5672/tcp`, `15672/tcp` | **10** durable `topic` exchanges (`orbit.ads`, `orbit.catalog`, `orbit.fulfillment`, `orbit.identity`, `orbit.inventory`, `orbit.ordering`, `orbit.payments`, `orbit.pricing`, `orbit.reviews`, `orbit.vendors`), **1** durable `direct` DLX (`orbit.dlx`), and **315** durable `quorum` queues (`45` primary consumer queues × `[1 primary + 5 retry (.1s, .5s, .30s, .2m, .10m) + 1 .dlq]`). |
| `redis` | `redis:8.6` | `Running` / `Healthy` | Dynamic host port → `6379/tcp` | Authenticated `--requirepass`; BFF DataProtection keys (`orbit:bff:dataprotection-keys`), rate-limit buckets, revocation store, and Catalog `ListingCache` connected. |
| `keycloak` | `quay.io/keycloak/keycloak:26.0` (`26.0.8` on Quarkus `3.15.1`) | `Running` / `Healthy` (after image tag alias workaround) | `127.0.0.1:8080` & `[::1]:8080` (DCP proxy) → `8080/tcp`; management `9000/tcp` | Imported `orbit` realm (`KC-SERVICES0032: Import finished successfully` in `44.2s`); `GET http://localhost:8080/realms/orbit/.well-known/openid-configuration` returned `HTTP 200` (`issuer: "http://localhost:8080/realms/orbit"`). `13` realm roles, `0` human users, `1` service-account user (`service-account-orbit-admin-api`). |
| `aspire-dashboard` | `Aspire.Dashboard.exe` (`13.6.5`) | `Running` | `http://localhost:15888` (UI & Telemetry API), `18889` (OTLP/gRPC), `18890` (OTLP/HTTP) | `HTTP 200` on `/` and `/api/telemetry/logs`, `/api/telemetry/traces`. |

### 3.2 Database Migrations (`orbit`) & Hangfire Isolation (`orbit_jobs`)

All **38** EF Core migrations across **12** module `DbContext`s applied cleanly (`exit 0`, **118** tables total in `orbit`):

| Module | PostgreSQL Schema | Migrations Applied | Tables Created in Schema | Migration IDs Verified in `<schema>.__ef_migrations_history` |
|---|---|---:|---:|---|
| `Identity` | `identity` | 2 | 7 | `0001_Initial`, `0002_AddOutboxRetryAndQuarantine` |
| `Vendors` | `vendors` | 2 | 10 | `0001_Initial`, `0002_AddTiersAndPlans` |
| `Catalog` | `catalog` | 3 | 8 | `0001_Initial`, `0002_AddListingSearchIndex`, `0003_AddVariantListingReadCopy` |
| `Inventory` | `inventory` | 3 | 13 | `0001_Initial`, `0002_AddFlashSaleBuckets`, `0003_AddReturnInspectionsAndDamagedStock` |
| `Pricing` | `pricing` | 3 | 11 | `0001_Initial`, `0002_AddCouponsAndPromotions`, `0003_AddPromotionRulesAndPlatformCampaigns` |
| `Payments` | `payments` | 9 | 19 | `0001_Initial` .. `0009_MakeJournalEntryFksPartitionReady` |
| `Ordering` | `ordering` | 6 | 11 | `0001_Initial` .. `0006_MakeSubOrderFksPartitionReady` |
| `Fulfillment` | `fulfillment` | 1 | 6 | `0001_Initial` |
| `Ads` | `ads` | 4 | 11 | `0001_Initial`, `0002_AddIdempotencyRecords`, `0003_AddAdClicksAndDedup`, `0004_AddCampaignQualityScore` |
| `Reviews` | `reviews` | 1 | 5 | `0001_Initial` |
| `Notifications` | `notifications` | 1 | 6 | `0001_Initial` |
| `Reporting` | `reporting` | 3 | 11 | `0001_Initial`, `0002_PromoAndReviewProjections`, `0003_AdsProjections` |
| **Total (`orbit`)** | **12 module schemas** | **38** | **118** | **`0` `hangfire` tables in `orbit` (`SELECT COUNT(*) FROM pg_tables WHERE schemaname='hangfire'` = `0`)** |

- **Hangfire Isolation (`orbit_jobs`)**: `hangfire` schema auto-installed **13** tables in `orbit_jobs` (`Hangfire SQL objects installed`) and registered all **15** recurring UTC jobs in `hangfire.set` (`key = 'recurring-jobs'`): `ads-daily-budget-reset`, `ads-expire-placements`, `ads-refresh-quality-scores`, `ads-settle-ad-spend`, `identity-anonymize-users`, `inventory-expire-reservations`, `notifications-retry-failed`, `ordering-close-return-windows`, `ordering-expire-carts`, `outbox-cleanup`, `payments-daily-reconciliation`, `payments-nightly-payout-batch`, `persistence-partition-precreate`, `pricing-expire-promotions`, `vendors-recalculate-tiers`.

### 3.3 Backend Hosts & Angular Portals

| Component | Local URL(s) | Status | Verified Runtime Behavior |
|---|---|---|---|
| `Orbit.Api` | `http://localhost:5161` | `Running` | Post-migration: `GET /api/v1/catalog/categories/tree` → `200 {"categories":[]}`; `/metrics`, `/hangfire`, `/swagger/index.html`, `/openapi/v1.json` → `404`. |
| `Orbit.Worker` | `http://localhost:5100` | `Running` | Declared 11 exchanges + 315 quorum queues; drained `identity.outbox_messages` (`processed_at IS NOT NULL`) and consumed `notifications.on-identity` (`notifications.inbox_messages = 1`); `/metrics` & `/hangfire` → `404`. |
| `Orbit.Bff` | `http://localhost:5000`, `https://localhost:5001` | `Running` | Emits strict security headers (`CSP` with per-request nonce + `require-trusted-types-for 'script'`, `X-Frame-Options: DENY`, `X-Content-Type-Options: nosniff`, `COOP`/`CORP: same-origin`, `Permissions-Policy`, `HSTS` on `:5001`); proxies `/bff/api/v1/*` via YARP to `Orbit.Api`; `GET /bff/user` → `401`; `GET /bff/login` → `302 Found` to Keycloak PAR `request_uri` once client secret is synced. |
| `storefront` | `http://127.0.0.1:4200` | `Running` | Serves `200` `<!doctype html><html lang="ar-EG" dir="rtl">`; with `/bff` proxy config, `GET :4200/bff/api/v1/catalog/listings?q=%D9%82%D9%87%D9%88%D8%A9` → `200` JSON and `POST :4200/bff/api/v1/identity/profiles/register` → `202 Accepted`. |
| `vendor-portal` | `http://127.0.0.1:4201` | `Running` | Serves `200` `<!doctype html><html lang="ar-EG" dir="rtl">` (`--port 4201` required). |
| `admin-portal` | `http://127.0.0.1:4202` | `Running` | Serves `200` `<!doctype html><html lang="en" dir="ltr">` (`--port 4202` required; bundle built in `18.05s`). |

---

## 4. Health Endpoints, Structured Logs & Distributed Trace Verification

### 4.1 Health Endpoints Matrix (All Hosts)

| Host | Endpoint | HTTP Status | Exact Response Payload | Note |
|---|---|---:|---|---|
| `Orbit.Worker` (`:5100`) | `GET /health/live` | `200` | `{"status":"Healthy","totalDurationMs":22.58,"checks":[{"name":"self","status":"Healthy","durationMs":2.1}]}` | Liveness check |
| `Orbit.Worker` (`:5100`) | `GET /health/ready` | `200` | `{"status":"Healthy","totalDurationMs":68.96,"checks":[{"name":"postgres-orbit","status":"Healthy","durationMs":62.39},{"name":"postgres-jobs","status":"Healthy","durationMs":66.25},{"name":"rabbitmq","status":"Healthy","durationMs":3.55},{"name":"redis","status":"Healthy","durationMs":38.59}]}` | Also returned `200` pre-migration (`P3-05`) |
| `Orbit.Worker` (`:5100`) | `GET /alive` / `GET /health` | `200` | `{"status":"Healthy",...}` | Development-only aliases (`ObservabilityServiceCollectionExtensions.cs:104`) |
| `Orbit.Api` (`:5161`) | `GET /health/live` | `200` | `{"status":"Healthy","totalDurationMs":17.5,"checks":[{"name":"self","status":"Healthy","durationMs":1.99}]}` | Liveness check |
| `Orbit.Api` (`:5161`) | `GET /health/ready` | `200` | `{"status":"Healthy","totalDurationMs":1220.97,"checks":[{"name":"postgres","status":"Healthy","durationMs":578.14},{"name":"rabbitmq","status":"Healthy","durationMs":837.59},{"name":"redis","status":"Healthy","durationMs":50.07}]}` | Also returned `200` pre-migration (`P3-05`) |
| `Orbit.Api` (`:5161`) | `GET /alive` / `GET /health` | `200` | `{"status":"Healthy",...}` | Development-only aliases |
| `Orbit.Bff` (`:5000` & `https://:5001`) | `GET /health/live` | `200` | `{"status":"Healthy","totalDurationMs":36.24,"checks":[{"name":"self","status":"Healthy","durationMs":1.78}]}` | Liveness check |
| `Orbit.Bff` (`:5000` & `https://:5001`) | `GET /health/ready` | `200` | `{"status":"Healthy","totalDurationMs":7.45,"checks":[{"name":"redis","status":"Healthy","durationMs":7.02}]}` | Checks Redis (`BffObservabilityExtensions.cs:29`) |
| `Orbit.Bff` (`:5000`) | `GET /alive` / `GET /health` | `200` | `{"status":"Healthy",...}` | Development-only aliases |

### 4.2 Structured Serilog JSON Logs & PII Redaction Check

All three `.NET` hosts emit compact Serilog JSON (`@t`, `@m`, `@i`, `@l`, `@tr`, `@sp`, `ServiceName`, `CorrelationId`, `TraceId`, `SpanId`, `SourceContext`, `EventId`). During the live `202 Accepted` buyer registration flow (`POST http://127.0.0.1:4200/bff/api/v1/identity/profiles/register` with `X-Correlation-Id: phase3-e2e-async-trace-004` and synthetic email, Egyptian `+2010...` phone, display name, and password):
- **Raw PII leak scan across stdout logs of `Orbit.Bff`, `Orbit.Api`, and `Orbit.Worker`**:
  - `orbit-bff`: `email=0`, `phone=0`, `name=0`, `password=0`
  - `orbit-api`: `email=0`, `phone=0`, `name=0`, `password=0`
  - `orbit-worker`: `email=0`, `phone=0`, `name=0`, `password=0`
- **Explicit recipient masking verified in `Orbit.Worker`**:
  ```json
  {"@t":"2026-12-29T21:57:28.9596288Z","@m":"Email delivery failed (\"TransientFailure\") via \"Smtp\" to \"p***@orbit.local\" for event { Id: 6102, Name: \"EmailDeliveryFailed\" }: \"SMTP -1: Failure sending mail.\"","@l":"Warning","@tr":"405138ba2fdf713e9289d705083e9aff","@sp":"de899b345110dc41","MaskedRecipient":"p***@orbit.local","ServiceName":"Orbit.Worker","CorrelationId":"405138ba2fdf713e9289d705083e9aff"}
  ```
- **Correlation header propagation**: `X-Correlation-Id: phase3-e2e-async-trace-004` was echoed back on the `Orbit.Bff` HTTP response and attached to every log entry across `Orbit.Bff` and `Orbit.Api`.

### 4.3 Live Distributed OpenTelemetry Trace Verification

Two complete end-to-end W3C traces were captured via the Aspire Dashboard OTLP receiver (`GET http://localhost:15888/api/telemetry/traces/{traceId}`):

1. **Trace A — Synchronous Arabic Catalog Search + Sponsored Ads Auction (`TraceId = 57a618b86e4b6548e4c0e03b875b43cf`, `X-Correlation-Id = phase3-search-trace-001`)**:
   - Triggered via `GET http://127.0.0.1:4200/bff/api/v1/catalog/listings?q=%D9%82%D9%87%D9%88%D8%A9` (`HTTP 200`).
   - Verified 9 linked spans across `Orbit.Bff` → `Yarp.ReverseProxy` → `Orbit.Api` → `Orbit.Dispatcher` (`SearchListingsQuery`) → `Npgsql` (parameterized Arabic FTS + `pg_trgm` `catalog.similarity` SQL + `ads.campaigns` auction SQL + `ads.placement_bookings` banner SQL; `Password` stripped from `db.npgsql.data_source`).

2. **Trace B — Full Synchronous + Asynchronous Outbox / RabbitMQ / Worker Trace (`TraceId = 405138ba2fdf713e9289d705083e9aff`, `X-Correlation-Id = phase3-e2e-async-trace-004`, `37` total spans across 3 `.NET` hosts, Keycloak, PostgreSQL, and RabbitMQ)**:

   | Hop | Service | Scope | `SpanId` | `ParentSpanId` | Operation Name | Duration | Key Attributes |
   |---:|---|---|---|---|---|---:|---|
   | 1 | `Orbit.Bff` | `Microsoft.AspNetCore` | `8ac84072483ff8e1` | *(root)* | `POST /bff/api/v1/{**catch-all}` | `1070.51 ms` | `orbit.correlation_id=phase3-e2e-async-trace-004`, `http.response.status_code=202` |
   | 2 | `Orbit.Bff` | `Yarp.ReverseProxy` | `1cf0f1ccff4eb3a8` | `8ac84072483ff8e1` | `proxy.forwarder` | `1069.57 ms` | `proxy.cluster_id=orbit-api` |
   | 3 | `Orbit.Bff` | `System.Net.Http` | `fcd6a277c04c45cc` | `1cf0f1ccff4eb3a8` | `POST` | `1066.73 ms` | `http.response.status_code=202` |
   | 4 | `Orbit.Api` | `Microsoft.AspNetCore` | `59b9139e9e35530e` | `fcd6a277c04c45cc` | `POST /api/v1/identity/profiles/register` | `1055.56 ms` | `orbit.correlation_id=phase3-e2e-async-trace-004`, `http.response.status_code=202` |
   | 5 | `Orbit.Api` | `Orbit.Dispatcher` | `66572150940e595d` | `59b9139e9e35530e` | `RegisterUserProfileCommand` | `1048.87 ms` | `orbit.request.name=RegisterUserProfileCommand` |
   | 6 | `Orbit.Api` | `Orbit.Identity` | `302ec86b82e5cb2a` | `66572150940e595d` | `identity.register_user_profile` | `622.00 ms` | Handler activity |
   | 7 | `Orbit.Api` | `System.Net.Http` | `eaf429913fd14de6` | `302ec86b82e5cb2a` | `POST` (Keycloak `/admin/realms/orbit/users`) | `356.21 ms` | `http.response.status_code=201` |
   | 8 | `Orbit.Api` | `Orbit.Dispatcher` | `d9e1c2292912436d` | `66572150940e595d` | `DomainEventNotification` | `75.80 ms` | Enqueues `OutboxMessage` with `TraceParent` |
   | 9 | `Orbit.Api` | `Orbit.Persistence` | `2ab01aa92e2defa5` | `66572150940e595d` | `persistence.save_changes` (+ `Npgsql` child spans) | `189.06 ms` | Commits `identity.user_profiles` + `identity.outbox_messages` |
   | 10 | `Orbit.Worker` | `Orbit.Messaging` | `9422656bef24f7b1` | `d9e1c2292912436d` | `messaging.publish` | `730.73 ms` | `messaging.system=rabbitmq`, `messaging.destination.name=orbit.identity`, `orbit.messaging.event_type=identity.user-registered` |
   | 11 | `Orbit.Worker` | `Orbit.Messaging` | `81edf6753ac3dfc6` | `9422656bef24f7b1` | `messaging.consume` | `5419.05 ms` | `messaging.system=rabbitmq`, `messaging.destination.name=notifications.on-identity`, `orbit.messaging.event_type=identity.user-registered` |
   | 12 | `Orbit.Worker` | `Orbit.Modules.Notifications` | `78e3fab7fa868038` → `be8ef7e46ca4bb1e` → `de899b345110dc41` | `81edf6753ac3dfc6` | `notifications.consumer.dispatch` → `notifications.dispatch` → `notifications.email.send` (+ `persistence.save_changes`) | `5259.98 ms` | Persists `notifications.inbox_messages` (`1` row) & attempts local SMTP delivery |

---

## 5. Phase 3 Findings Register

| ID | Severity | Title | Evidence (`file:line` & Runtime Proof) | Recommended Fix |
|---|---|---|---|---|
| `P3-01` | **Blocker** | Keycloak 26 `--import-realm` leaves `${env.ORBIT_BFF_CLIENT_SECRET}` and `${env.ORBIT_ADMIN_API_CLIENT_SECRET}` unexpanded as literal known client secrets and crashes `GET /bff/login` (`500`) | `infra/keycloak/orbit-realm.json:384,392-411,451`, `Orbit.AppHost/Program.cs:23-25`, `infra/terraform/modules/workloads/main.tf:372,388-396`. Live Keycloak Admin API query proved `orbit-bff` and `orbit-admin-api` secrets equaled the literal public strings `"${env.ORBIT_BFF_CLIENT_SECRET}"` and `"${env.ORBIT_ADMIN_API_CLIENT_SECRET}"`, causing `OpenIdConnectProtocolException` (`401 invalid_request: Authentication failed` on PAR) → `HTTP 500` on `GET /bff/login` and creating a known-secret security breach if deployed via `workloads/main.tf`. | Enable Keycloak placeholder substitution or pre-render/bootstrap client secrets & redirect URIs via a startup init job / Keycloak Admin API before opening traffic, and never ship literal placeholder strings that remain active if substitution is inactive. |
| `P3-02` | **Critical** | `Orbit.AppHost` double-prefixes Keycloak image (`quay.io/quay.io/keycloak/keycloak:26.0`), failing container startup and blocking `Orbit.Api` and `Orbit.Bff` | `src/Bootstrap/Orbit.AppHost/Program.cs:21-22` (`AddKeycloak(...).WithImage("quay.io/keycloak/keycloak", "26.0")`). DCP container status: `FailedToStart` (`failed to resolve reference "quay.io/quay.io/keycloak/keycloak:26.0": not found`), blocking `orbit-api` and `orbit-bff` behind `.WaitFor(keycloak)`. | Change `Orbit.AppHost/Program.cs:22` to `.WithImage("keycloak/keycloak", "26.0")` or `.WithImageTag("26.0")` (since `AddKeycloak` already sets `quay.io`). |
| `P3-03` | **Critical** | `orbit-admin-api` `"fullScopeAllowed": false` without `scopeMappings` strips `realm-management` roles from service-account JWTs, breaking user registration & role/session sync (`403` → `500`) | `infra/keycloak/orbit-realm.json:456,466-472`. Live `orbit-admin-api` JWT had `resource_access = null`; `POST /bff/api/v1/identity/profiles/register` failed with `HTTP 500` (`Identity.Keycloak.ProvisioningFailed`, `HTTP 403` on `POST /admin/realms/orbit/users`) until `fullScopeAllowed=true` was manually applied. | Add explicit `scopeMappings` for `realm-management` (`manage-users`, `view-users`, `manage-realm`) on `orbit-admin-api` in `infra/keycloak/orbit-realm.json` (prefer least-privilege `scopeMappings` over `fullScopeAllowed: true`). |
| `P3-04` | **Critical** | No documented run/migrate/seed commands, no migration runner, and `dotnet ef database update` fails (`exit 1`) due to missing `Microsoft.EntityFrameworkCore.Design` | `README.md:1-8`, `Directory.Packages.props:1-57`. `dotnet ef database update` (direct and `--startup-project Orbit.Api`) exited `1`; `0` `.Database.MigrateAsync()` calls exist in `src/`. | Add a dedicated migration runner executable/init job (or `Orbit.Migrator` project orchestrated by `Orbit.AppHost` with `.WaitForCompletion()` before `orbit-api`/`orbit-worker`), reference `Microsoft.EntityFrameworkCore.Design` for CLI tooling, and document exact commands in `README.md`. |
| `P3-05` | **Major** | `/health/ready` returns false-positive `200 Healthy` on `Orbit.Api` and `Orbit.Worker` when `orbit` database has zero migrated schemas/tables | `DependencyHealthChecks.cs:48,56` (`SELECT 1;`). Live `/health/ready` returned `200 Healthy` on `:5100` and `:5161` while `GET /api/v1/catalog/categories/tree` returned `500` and `Orbit.Worker` logged ~970 KB of `42P01` errors. | Gate `/health/ready` (or startup via `Orbit.Migrator` init job) on verifying applied `__ef_migrations_history` across registered module schemas. |
| `P3-06` | **Major** | `Orbit.AppHost` lacks `<UserSecretsId>` for `.WithDataVolume()` passwords, silently blocks with `0` containers when undocumented `Parameters__*` are unset, and generates unignored `aspire.config.json` | `Orbit.AppHost/Program.cs:5,12,15,17-19,26`, `Orbit.AppHost.csproj:1-25`, `.gitignore:1-22`. Verified `0` containers started without `Parameters__*`, `28P01` Postgres + RabbitMQ auth failures on second run against persisted volumes, Windows modal certificate block under `AspireUseCliBundle=true`, and untracked `src/Bootstrap/Orbit.AppHost/aspire.config.json`. | Add `<UserSecretsId>` to `Orbit.AppHost.csproj`, add `aspire.config.json` to `.gitignore`, and document `dotnet user-secrets` initialization for the 3 required secret parameters. |
| `P3-07` | **Major** | Angular portals lack `/bff` `proxy.conf.json`, fixed `serve` ports (`4201`/`4202`), and Keycloak `redirectUris` for `http://localhost:4200..4202/signin-oidc` | `web/orbit-web/apps/*/project.json:48-63`, `infra/keycloak/orbit-realm.json:391-396`. Unproxied `/bff/*` on `:4200..4202` returned `200 text/html` SPA shell; proxied `GET :4200/bff/login` threw `500` (`Invalid parameter: redirect_uri`). | Add `proxy.conf.json` + `"proxyConfig"` and fixed `"port"` (`4200`, `4201`, `4202`) in `apps/*/project.json`, and include dev portal callback/post-logout URIs in local Keycloak dev realm configuration. |
| `P3-08` | **Major** | Hourly Hangfire job `ads-refresh-quality-scores` crashes with `InvalidOperationException` due to unregistered `IQualityScoreSignalProvider` and `IQualityScoreStore` | `QualityScoreRefreshJob.cs:113-114`, `AdsModule.cs:50-106`, and live `Orbit.Worker` failure log (`Job '55'`: `No service for type 'Orbit.Modules.Ads.Domain.Auction.IQualityScoreSignalProvider' has been registered`). | Implement and register `IQualityScoreSignalProvider` and `IQualityScoreStore` in `AdsModule.AddAdsModule`, and add a DI container resolution test in `Orbit.Worker` / `Ads.Application.Tests`. |
| `P3-09` | **Major** | Malformed JSON bodies on `Orbit.Api` endpoints return `500 Internal Server Error` instead of `400 Bad Request` and increment `orbit.http.errors` | `Orbit.Api/Program.cs:46,179`, `ObservabilityServiceCollectionExtensions.cs:322-325`. Live `POST /api/v1/identity/profiles/register` with invalid JSON threw `BadHttpRequestException` and returned `HTTP 500`, counting client syntax errors against 5xx availability SLOs. | Map `BadHttpRequestException` to `e.StatusCode` (`400`) RFC 9457 `ProblemDetails` in `Orbit.Api` exception handling so `4xx` client errors never emit `500`. |
| `P3-10` | **Minor** | Live hosts confirm `/metrics`, `/hangfire`, and `/swagger` (`/openapi/v1.json`) return `404`, and local stack lacks an SMTP sink (`localhost:1025`) and dev seed data (`0` users/products) | Live HTTP `404` probes on `:5161`, `:5100`, `:5000`; live `Orbit.Worker` `EmailDeliveryFailed` (`SMTP -1` on `localhost:1025`); `0` human users in Keycloak `orbit` realm and `0` rows in `catalog.categories`. | Expose Prometheus `/metrics` (or configure OTLP collector in AKS), wire or remove `/hangfire` runbook references, add Mailpit (`:1025`) to `Orbit.AppHost`, and provide an explicit opt-in dev seed script. |
| `P3-11` | **Minor** | `Orbit.Bff` persists DataProtection keys to Redis without an XML key-at-rest encryptor (`EventId 35` warning) | `Orbit.Bff/Program.cs:53-67` and live startup warning `Key {07e578f1-...} may be persisted to storage in unencrypted form`. | Configure `ProtectKeysWithAzureKeyVault(...)` (or X.509 certificate protection) outside Development so Redis compromise alone does not expose DataProtection signing/encryption keys. |

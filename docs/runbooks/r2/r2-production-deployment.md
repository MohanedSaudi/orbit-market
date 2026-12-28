# Runbook: R2 Zero-Downtime Deployment, Hangfire Isolation & Contract Gate

- **Scope:** Release 2 production rollout on AKS (`orbit-prod`, `orbit-messaging`), PostgreSQL 18 HA (`psql-orbit-<env>-mena`), Hangfire DB isolation (`D-03` / `ADR-0018`), and OpenAPI/AsyncAPI contract-drift verification (`ORB-121`).

## 1. Pre-Flight Quality & Contract Diff Gate (Mandatory Before Cutover)
1. Run the local/CI verification gate and verify **zero breaking contract drift**:
   ```bash
   node scripts/verify-pr.mjs
   dotnet test tests/Orbit.Api.Tests --no-build --filter "FullyQualifiedName~OpenApiAndAsyncApiContractDriftTests"
   ```
   - `OpenApiSpec_MatchesAllOrbitApiEndpoints_WithZeroBreakingDrift` verifies every live `Orbit.Api` route and HTTP method against `docs/contracts/openapi.json`.
   - `AsyncApiSpec_MatchesAllModuleIntegrationEvents_WithZeroBreakingDrift` verifies every `Orbit.Modules.*.Contracts` event type and property against `docs/contracts/asyncapi.yaml`.
   - Never drop or rename published routes/fields in-place. Intentional additive contract updates must be regenerated with `ORBIT_GENERATE_CONTRACTS=1` and reviewed in PR diff before release.
2. Validate MENA Terraform IaC policies (`max_unavailable = "0"`, `max_surge = "1"`, `min_available = "1"`, `orbit_jobs` DB, Key Vault CSI secrets):
   ```bash
   cd infra/terraform/environments/prod && terraform test
   ```

## 2. Hangfire DB Isolation Verification (`D-03` / `ADR-0018`)
1. Confirm Kubernetes/Key Vault wiring injects `ConnectionStrings__orbit-jobs` (`orbit-jobs-db-connection`) **only** into `orbit-worker` (never `orbit-api` or `orbit-bff`), and `WorkerServiceRegistration.ResolveHangfireConnectionString` never falls back to `ConnectionStrings:orbit`:
   ```bash
   kubectl -n orbit-prod get deploy orbit-worker -o jsonpath='{.spec.template.spec.containers[0].env[*].name}'; echo
   kubectl -n orbit-prod get deploy orbit-api -o jsonpath='{.spec.template.spec.containers[0].env[*].name}'; echo
   ```
2. Verify in PostgreSQL (`psql-orbit-prod-mena`) that `orbit_market` (OLTP primary) contains **zero** Hangfire tables and all Hangfire polling runs inside `orbit_jobs` (`hangfire` schema, bounded pool `MaxPoolSize=10`):
   ```sql
   -- Run against orbit_market: MUST return 0 rows
   SELECT schemaname, tablename FROM pg_tables WHERE schemaname = 'hangfire';

   -- Run against orbit_jobs: MUST list Hangfire schema tables & active worker sessions
   SELECT count(*) AS hangfire_tables FROM pg_tables WHERE schemaname = 'hangfire';
   SELECT datname, usename, state, count(*) FROM pg_stat_activity
   WHERE datname IN ('orbit_market', 'orbit_jobs') GROUP BY 1, 2, 3 ORDER BY 1, 2;
   ```
3. Verify the Hangfire Admin dashboard (`/hangfire`, `Admin` policy) shows all **15** recurring UTC jobs healthy across queues `["critical", "default", "maintenance"]`:
   - Platform/Messaging: `outbox-cleanup` (`0 * * * *`), `persistence-partition-precreate` (`0 2 * * *`).
   - R2 Payments/Ads/Commerce: `payments-nightly-payout-batch` (`0 1 * * *`), `payments-daily-reconciliation` (`0 2 * * *`), `ads-settle-ad-spend` (`0 * * * *`), `ads-daily-budget-reset` (`0 0 * * *`), `ads-expire-placements` (`*/5 * * * *`), `ads-refresh-quality-scores` (`0 * * * *`), `pricing-expire-promotions` (`*/5 * * * *`), `vendors-recalculate-tiers` (`0 2 1 * *`), plus R1 `identity-anonymize-users`, `inventory-expire-reservations`, `ordering-expire-carts`, `ordering-close-return-windows`, and notification retries.
4. **Remediation if isolation fails:** Halt cutover immediately, rotate/fix Key Vault secret `orbit-jobs-db-connection` to target `Database=orbit_jobs`, restart `orbit-worker`, and re-run the SQL assertions above.

## 3. Zero-Downtime R2 Rollout Sequence
1. **Expand-only database migrations & partitions:** Apply expand-only EF Core migrations to `orbit_market` first (additive columns/tables/indexes only; never drop columns read by R1 pods). Confirm `persistence-partition-precreate` has created current + next-month partitions for `sub_orders`, `journal_entries`, and all 10 module outbox tables (`identity`, `ordering`, `payments`, `pricing`, `vendors`, `reviews`, `catalog`, `inventory`, `fulfillment`, `ads`).
2. **Staged AKS RollingUpdate (`maxUnavailable=0`, `maxSurge=1`, `pdb-orbit-*` `minAvailable=1`):**
   ```bash
   kubectl -n orbit-prod set image deployment/orbit-worker worker=$ACR/orbit-worker:$R2_TAG
   kubectl -n orbit-prod rollout status deployment/orbit-worker --timeout=5m
   kubectl -n orbit-prod set image deployment/orbit-api api=$ACR/orbit-api:$R2_TAG
   kubectl -n orbit-prod rollout status deployment/orbit-api --timeout=5m
   kubectl -n orbit-prod set image deployment/orbit-bff bff=$ACR/orbit-bff:$R2_TAG
   kubectl -n orbit-prod rollout status deployment/orbit-bff --timeout=5m
   ```
3. **Web portals & Cairo CDN:** Deploy `storefront`, `vendor-portal`, and `admin-portal` bundles and purge immutable-edge entrypoints on Azure Front Door Premium only after `orbit-bff` rollout succeeds.

## 4. Post-Deploy Verification & Zero-Downtime Rollback
1. Verify `GET /health/live` and `GET /health/ready` return `200 Healthy` on `orbit-api`, `orbit-worker`, and `orbit-bff`.
2. Confirm Prometheus alerts remain silent for 15 minutes (`OrbitCheckoutAvailabilityFastBurn`, `OrbitLoginAvailabilityFastBurn`, `OrbitReadLatencyP95Breach`, `OrbitCheckoutLatencyP95Breach`, `OrbitOutboxLagHigh`, `OrbitRabbitMqDlqNonZero`).
3. Run finance sanity check: `GET /api/v1/payments/ledger/trial-balance?currency=EGP` (`totalDebitsMinorUnits === totalCreditsMinorUnits`).
4. **Rollback (if any SLO or readiness gate breaches):** Roll back workloads in reverse order (`orbit-bff` -> `orbit-api` -> `orbit-worker`) via `kubectl -n orbit-prod rollout undo deployment/<name>`. Because R2 migrations are expand-only, **do not** run destructive down-migrations; use [PITR Restore](../pitr-restore.md) only for data corruption.

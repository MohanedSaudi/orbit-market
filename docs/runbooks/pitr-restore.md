# Runbook: PostgreSQL 18 Point-in-Time Recovery (PITR)

- **Targets:** RPO <= 5 minutes | RTO <= 30 minutes (`00-overview.md`)
- **Scope:** Azure Database for PostgreSQL Flexible Server (`psql-orbit-<env>-mena`) hosting `orbit_market`, `orbit_jobs` (Hangfire), and `keycloak`.

## 1. Triage & Cut-off Selection
1. Identify the **earliest bad UTC timestamp** (`T_fault`, e.g., destructive DML/DDL commit time).
2. Choose `T_restore` strictly **<= 5 minutes before `T_fault`** (typically `T_fault - 2m`) so RPO <= 5 min is satisfied.
3. Freeze mutating traffic before cutover:
   ```bash
   kubectl -n orbit-prod scale deployment orbit-worker --replicas=0
   kubectl -n orbit-prod scale deployment orbit-api --replicas=0
   ```
   *(Keep `orbit-bff` running or return maintenance status at Front Door if checkout/auth must pause cleanly.)*

## 2. Execute Azure PITR Restore
Restore into a **new** server instance (Azure Flexible Server does not overwrite in-place):
```bash
az postgres flexible-server restore \
  --resource-group rg-orbit-prod-mena \
  --name psql-orbit-prod-restore \
  --source-server psql-orbit-prod-mena \
  --restore-time "<T_restore_UTC_ISO8601>"
```
- If `uaenorth` is unavailable, run `az postgres flexible-server geo-restore` using the `qatarcentral` geo-redundant backup (`geo_redundant_backup_enabled = true`).
- Wait until `az postgres flexible-server show --query state -o tsv` reports `Ready`.
- Verify private subnet/DNS integration and Entra Workload Identity admin (`id-orbit-workloads-prod`) match `infra/terraform/modules/postgres/main.tf`.

## 3. Cutover & Secret Rotation
1. Update Azure Key Vault secret `Postgres--ConnectionString` (in `kv-orbit-<env>-...`) to point to `psql-orbit-prod-restore.postgres.database.azure.com` (covering `orbit_market` and `orbit_jobs`).
2. Restart workloads so Secrets Store CSI refreshes mounted secrets:
   ```bash
   kubectl -n orbit-prod rollout restart deployment orbit-keycloak orbit-api orbit-worker
   kubectl -n orbit-prod rollout status deployment orbit-api --timeout=5m
   kubectl -n orbit-prod rollout status deployment orbit-worker --timeout=5m
   ```

## 4. Post-Restore Verification (Mandatory)
1. **Health readiness:** Confirm `GET /health/live` and `GET /health/ready` return `200 Healthy` on `orbit-api`, `orbit-worker`, and `orbit-bff`.
2. **Ledger invariant:** Query `GET /api/v1/payments/ledger/trial-balance?currency=EGP` (FinanceOfficer token) and verify `totalDebitsMinorUnits === totalCreditsMinorUnits`.
3. **Outbox & Hangfire (`orbit_jobs`):**
   - Check `orbit_outbox_oldest_pending_age_seconds` drains below 30s.
   - Verify recurring Hangfire jobs (`PaymentsReconciliationWorkerJob`, reservation expiry, outbox cleanup) resume without stuck locks.
4. **Reconciliation:** Trigger/inspect `GET /api/v1/payments/reconciliation` against Paymob/courier provider records for the window between `T_restore` and `T_fault` to catch any external webhooks that occurred during the lost window.

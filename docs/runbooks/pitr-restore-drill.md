# Runbook: Automated PITR Restore Drill

Proves **RPO <= 5 minutes** and **RTO <= 30 minutes** via `scripts/pitr-restore-drill.mjs` and its unit/SLA test suite `scripts/pitr-restore-drill.test.mjs`.

## Prerequisites
- **Node.js** >= 20 (zero external npm packages required).
- **Local WAL simulation (`--mode local-docker`):** Docker Engine running (`postgres:18-alpine`).
- **Azure staging/DR drill (`--mode azure`):** Azure CLI (`az`) authenticated with restore permissions on the target resource group; staging PostgreSQL Flexible Server provisioned via `infra/terraform/modules/postgres/`.

## 1. Run Unit & SLA Contract Assertions
```bash
node --test scripts/pitr-restore-drill.test.mjs
```

## 2. Run Local PostgreSQL 18 WAL PITR Drill
Seeds a drill marker table and balanced EGP journal lines, captures `T_marker`, captures `T_restore`, simulates destructive data loss (`DROP TABLE`) after `T_fault`, switches WAL, restores from `pg_basebackup` + WAL archive to `T_restore`, and asserts marker recovery + balanced ledger + RPO <= 5m + RTO <= 30m:
```bash
node scripts/pitr-restore-drill.mjs --mode local-docker
```

## 3. Run Against Staging Azure PostgreSQL + Live Service Smoke Checks
```bash
# Dry-run command & SLA check first
node scripts/pitr-restore-drill.mjs \
  --mode azure \
  --resource-group rg-orbit-staging-mena \
  --source-server psql-orbit-staging-mena \
  --restored-server psql-orbit-staging-restore \
  --dry-run

# Live staging restore + health & EGP trial-balance smoke check
ORBIT_FINANCE_TOKEN="<finance-bearer-token>" node scripts/pitr-restore-drill.mjs \
  --mode azure \
  --resource-group rg-orbit-staging-mena \
  --source-server psql-orbit-staging-mena \
  --restored-server psql-orbit-staging-restore \
  --api-url https://staging-api.orbitmarket.example \
  --worker-url https://staging-worker.orbitmarket.example \
  --bff-url https://staging-bff.orbitmarket.example
```

## Acceptance Criteria
- `rpoPass === true` (`rpoSeconds <= 300`, i.e., <= 5 min before fault).
- `rtoPass === true` (`rtoSeconds <= 1800`, i.e., <= 30 min restore duration).
- Seeded marker row recovered and post-fault destructive change excluded.
- `GET /health/live` and `GET /health/ready` return `200 Healthy`; EGP trial balance has `totalDebitsMinorUnits === totalCreditsMinorUnits`.

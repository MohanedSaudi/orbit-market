# Orbit Market — MENA Production Terraform (`uaenorth` / `qatarcentral` + Cairo PoP)

Implements **ADR-0020** ([0020-mena-cloud-infrastructure.md](../../docs/adr/0020-mena-cloud-infrastructure.md)) for task `ORB-073`.

## Architecture Overview
- **Edge & Cairo CDN PoP (`modules/edge-cdn`):** Azure Front Door Premium + WAF (`OWASP DRS 2.1`, rate limiting on `/auth/`, `/otp/`, `/checkout/`), Cairo edge caching for public catalog/static assets, cache bypass for `/api/`, `/auth/`, `/bff/`, `/checkout/`.
- **Compute & Quorum Messaging (`modules/aks-platform`, `modules/workloads`):** Multi-AZ AKS (`uaenorth`) hosting `Api`, `Worker`, `Bff` (`RollingUpdate` with `maxUnavailable=0`, `maxSurge=1`, `PodDisruptionBudget`, HPA), `Keycloak 26.x` (mounting `infra/keycloak/orbit-realm.json`), and a **3-node RabbitMQ quorum cluster** (`default_queue_type = quorum`).
- **PostgreSQL 18 HA + PITR (`modules/postgres`):** Azure Database for PostgreSQL Flexible Server (`version = "18"`, `ZoneRedundant` HA, 35-day geo-redundant PITR backups to `qatarcentral`, private subnet). Provisions `orbit_market`, `orbit_jobs` (Hangfire isolation), and `keycloak`.
- **Redis HA (`modules/redis`):** Azure Cache for Redis Premium across 3 AZs (`TLS 1.2+`, `noeviction`, Private Endpoint) for encrypted BFF sessions and synchronous `sid`/`not-before` logout revocation.
- **Secrets Vault (`modules/vault`):** Azure Key Vault (RBAC, purge protection, Private Endpoint) mounted into pods via AKS Workload Identity and Secrets Store CSI (`SecretProviderClass`). **Zero secrets in Terraform files.**
- **SLO Burn-Rate Alerts (`modules/observability`):** Azure Monitor Managed Prometheus + Managed Grafana with multi-window burn-rate alerts (99.95% Checkout & Login SLO, read p95 < 150 ms, checkout p95 < 2 s, outbox lag, RabbitMQ DLQ).

## Prerequisites & State Bootstrap
1. Bootstrap an Azure Storage Account + Container (`tfstate`) in `uaenorth` for remote state.
2. Pre-populate Key Vault secrets (`Postgres--ConnectionString`, `Redis--ConnectionString`, `RabbitMQ--ErlangCookie`, `RabbitMQ--Password`, `Keycloak--AdminPassword`, `Paymob--HmacSecret`) via CI/secure operator session—never commit `.tfvars` with secrets.
3. Configure OIDC federation for GitHub Actions (`use_oidc = true` in `backend.tf`).

## Validation & Apply Commands
```bash
terraform fmt -check -recursive infra/terraform
terraform -chdir=infra/terraform/environments/prod init -backend=false
terraform -chdir=infra/terraform/environments/prod validate
terraform -chdir=infra/terraform/environments/prod test
```

To plan & apply against a live Azure subscription:
```bash
cp infra/terraform/environments/prod/terraform.tfvars.example infra/terraform/environments/prod/prod.tfvars
terraform -chdir=infra/terraform/environments/prod init \
  -backend-config="resource_group_name=rg-orbit-tfstate" \
  -backend-config="storage_account_name=storbittfstate" \
  -backend-config="container_name=tfstate" \
  -backend-config="key=prod.tfstate"
terraform -chdir=infra/terraform/environments/prod plan -var-file=prod.tfvars -out=prod.tfplan
terraform -chdir=infra/terraform/environments/prod apply prod.tfplan
```

## PITR Restore & Synthetic SLO Alert Verification
- **PITR Restore (RPO <= 5 min, RTO <= 30 min):**
  `az postgres flexible-server restore --resource-group rg-orbit-prod-mena --name psql-orbit-prod-restore --source-server psql-orbit-prod-mena --restore-time "<UTC-ISO8601>"`
- **Synthetic SLO Alert Check:** Inject synthetic 5xx responses on staging `/api/checkout` or `/auth/` and confirm `OrbitCheckoutAvailabilityFastBurn` / `OrbitLoginAvailabilityFastBurn` fire in Azure Monitor Prometheus within 2 minutes.

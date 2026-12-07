# ADR-0020: MENA Cloud Production Infrastructure (Azure UAE North / Qatar Central + Cairo PoP)

- **Status:** Accepted
- **Date:** 2026-12-07
- **Task:** `ORB-073`
- **Related Specs:** `docs/spec/00-overview.md`, `docs/spec/01-architecture-rules.md`, `docs/plans/reconciled-plan.md` (`D-03`)

## Context

Orbit Market targets an R1 launch in Egypt (EGP, Arabic RTL + English) with expansion across MENA. Non-functional requirements (`00-overview.md`) mandate:
- **Availability:** 99.95% for Checkout and Login.
- **Latency:** p95 read < 150 ms, write < 400 ms, checkout < 2 s.
- **Durability:** RPO <= 5 minutes, RTO <= 30 minutes, tested PITR restores.
- **Architecture (`01-architecture-rules.md`):** Three deployables (`Api`, `Worker`, `Bff`) plus `Keycloak 26.x`, PostgreSQL 18 (per-module schemas + dedicated `orbit_jobs` Hangfire database per `D-03`), Redis (fail-closed `sid`/`not-before` immediate logout and encrypted BFF sessions), RabbitMQ with durable quorum queues, secrets in a vault (zero secrets in code), and OpenTelemetry + SLO burn-rate alerts.

No cloud provider was previously selected in `docs/adr/`.

## Decision

1. **Cloud Provider & MENA Regions:**
   - Primary production region: **Azure UAE North (`uaenorth`)** with 3 Availability Zones (`1`, `2`, `3`).
   - Geo-redundant backup/DR region: **Azure Qatar Central (`qatarcentral`)**.
   - Rationale: Both `uaenorth` and `qatarcentral` are sovereign-compliant GCC/MENA Azure regions with full Availability Zone support and built-in paired/geo-redundant storage replication, while keeping network RTT to Egypt low when paired with an Egypt edge PoP.

2. **Edge & Cairo CDN PoP:**
   - **Azure Front Door Premium (`Premium_AzureFrontDoor`) + WAF** serves as the edge ingress with an edge PoP in **Cairo, Egypt**, Private Link origin connectivity to the `Bff` inside the VNet, OWASP DRS rules, rate-limiting on login/OTP/checkout, and edge caching for public Storefront catalog/static routes (bypassing `/api/`, `/auth/`, `/checkout/`).
   - Optional Cloudflare DNS/CDN front-end remains compatible at the DNS layer if desired later without changing origin topology.

3. **Compute & Messaging Orchestration:**
   - **Azure Kubernetes Service (AKS)** across 3 AZs hosts `Api`, `Worker`, `Bff`, `Keycloak 26.x`, and a **3-node RabbitMQ quorum cluster** (`default_queue_type = quorum`) on a dedicated `messaging` node pool.
   - `Api`, `Worker`, and `Bff` deploy with `RollingUpdate` (`maxUnavailable = 0`, `maxSurge = 1`), `PodDisruptionBudget` (`minAvailable >= 1`), readiness/liveness probes, and Horizontal Pod Autoscalers for zero-downtime rollouts.
   - Rationale: Azure offers no native managed RabbitMQ PaaS supporting quorum queues; running a 3-AZ RabbitMQ quorum StatefulSet on AKS provides native quorum-queue replication, publisher confirms, and unified OTel/Prometheus scraping.

4. **Managed Data & Secrets:**
   - **PostgreSQL 18 HA + PITR:** Azure Database for PostgreSQL Flexible Server (`version = "18"`, `ZoneRedundant` HA across AZs, 35-day geo-redundant PITR backups to `qatarcentral`, private delegated subnet). Hosts `orbit_market`, `orbit_jobs` (Hangfire isolation per `D-03`), and `keycloak` databases. *(Verify regional PostgreSQL 18 GA availability at apply time; parameterized via `var.postgres_version`.)*
   - **Redis HA:** Azure Cache for Redis Premium across 3 AZs (`minimum_tls_version = "1.2"`, Private Endpoint, `noeviction` memory policy) so BFF session state and synchronous `sid`/`not-before` revocation never silently evict keys.
   - **Secrets Vault:** Azure Key Vault with RBAC authorization, purge protection, Private Endpoint, and AKS Workload Identity + Secrets Store CSI Driver.

5. **Observability & SLO Burn-Rate Alerts:**
   - **Azure Monitor Workspace (Managed Prometheus) + Azure Managed Grafana** with `azurerm_monitor_alert_prometheus_rule_group` implementing multi-window, multi-burn-rate SLO alerts for 99.95% Checkout/Login availability, p95 read/write/checkout latency, outbox lag, RabbitMQ DLQ growth, and Redis availability.

## Consequences

- **Positive:** Single-provider Azure graph (`azurerm` + `kubernetes`), zero hardcoded secrets, Private Link isolation for data/vault planes, Cairo edge caching, and native quorum-queue RabbitMQ support.
- **Trade-offs:** Operating RabbitMQ on AKS adds StatefulSet storage/upgrade lifecycle ownership compared to a fully managed broker; mitigated by dedicated 3-AZ node pools, anti-affinity, automated Prometheus alerts, and documented PITR/chaos runbooks.

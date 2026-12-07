# Orbit Market — k6 Release 1 Baseline Load Suite (`ORB-070`)

Modular k6 baseline load suite validating Release 1 non-functional requirements (`docs/spec/00-overview.md`) against local Aspire or MENA staging environments.

## Suite Overview & Automated Threshold Gates

| Script | Workload | Default `baseline` Profile | Automated Thresholds |
|---|---|---|---|
| `browse-search.js` | Bilingual AR/EN catalog search (`أ/إ/ا`, `ة/ه`, facets), category tree, keyset pagination, PDP details | `1,500 RPS` (`constant-arrival-rate`, `5m`) | `http_req_duration{type:read}` `p(95)<150`, `http_req_failed` `rate==0` |
| `login-storm.js` | BFF OIDC Auth Code + PKCE (`/bff/login` → Keycloak `orbit-browser` → `/signin-oidc` → `/bff/user`, `/profiles/me`, `/sessions`, `/bff/logout` w/ `X-CSRF: 1` & `Origin`) or `AUTH_MODE=token` | Ramp to `100 RPS` burst (`ramping-arrival-rate`, `3.5m`) | `read p(95)<150`, `write p(95)<400`, `http_req_failed` `rate==0` |
| `checkout-soak.js` | Multi-vendor cart (`>=2` distinct stores) → `POST /api/v1/ordering/checkout` (`202`, `Idempotency-Key`, `Card`/`Meeza`/`MobileWallet`, Egypt `EG` address) + periodic idempotent replay + status poll | `25 checkouts/s` (`constant-arrival-rate`, `30m`) | `read p(95)<150`, `write p(95)<400`, `checkout p(95)<2000`, `http_req_failed` `rate==0` |

## Files

- `lib/config.js` — Shared env vars, threshold builder, CSRF/Bearer headers, idempotency key & seed helpers.
- `browse-search.js` — 1.5k RPS Arabic/English browse, search, pagination, and PDP script.
- `login-storm.js` — BFF OIDC + Keycloak + Redis session storm (and `AUTH_MODE=token` direct API mode).
- `checkout-soak.js` — Multi-vendor checkout soak with Egypt shipping addresses and idempotent replay verification.
- `seed-data.sample.json` — Sample MENA seed manifest (replace placeholder credentials in a gitignored staging seed file via `SEED_FILE`).
- `run.mjs` — Zero-dependency Node.js offline validator (`--validate`) and runner (native `k6` or Docker `grafana/k6`).

## Prerequisites & MENA Staging Dataset Seeding

1. **Catalog dataset (`browse-search.js`)**: Seed 50k–100k published bilingual (`title_ar`, `title_en`, `brand`) products across categories and active stores so `catalog.products` GIN (`search_vector`, `pg_trgm`) and partial btree indexes reflect R1 staging cardinality, and warm Redis `ListingCache` (`60s` TTL) or test cold vs. warm explicitly.
2. **Identity / Keycloak pool (`login-storm.js`)**: Provision >=500 verified buyer accounts in the `orbit` realm (`emailVerified=true`, LoA 1 password without mandatory TOTP) and pass them via a staging-only `SEED_FILE` (never commit real passwords/tokens). Spreading across >=500 buyers prevents tripping Keycloak's per-user brute-force protector (`failureFactor: 5`).
3. **Inventory & Pricing pool (`checkout-soak.js`)**: Seed >=50 SKUs across >=10 active vendors with high `on_hand` (e.g., `100,000` units/SKU) and active EGP VAT-inclusive price lists so baseline soak measures steady-state saga/DB/outbox behavior rather than single-SKU stock exhaustion (flash-sale contention is an R2 scenario).
4. **API Host Registration**: `Orbit.Api` registers `AddCatalogAuthorization()`, `AddCatalogModule(...)`, and `MapCatalogEndpoints()` alongside Identity, Ordering, Payments, and Reporting so all three k6 scripts run directly against `Orbit.Api` or via `Orbit.Bff`.

## Running Locally & in Staging

### 1. Offline syntax & threshold contract validation (no `k6` required)
```bash
node tests/Load/k6/run.mjs --validate
```

### 2. Local smoke check (Aspire / Docker)
```bash
BASE_URL=http://localhost:5002 BFF_URL=http://localhost:5000 \
  node tests/Load/k6/run.mjs --suite all --profile smoke
```
Use `--docker` to force `grafana/k6:latest` when `k6` is not on `PATH`.

### 3. Staging R1 baseline execution
```bash
BASE_URL=https://staging.orbit.market \
BFF_URL=https://staging.orbit.market \
ORIGIN=https://staging.orbit.market \
SEED_FILE=/secure/staging-seed.json \
  node tests/Load/k6/run.mjs --suite browse --profile baseline

BFF_URL=https://staging.orbit.market \
ORIGIN=https://staging.orbit.market \
SEED_FILE=/secure/staging-seed.json \
  node tests/Load/k6/run.mjs --suite login --profile baseline

BASE_URL=https://staging.orbit.market \
SEED_FILE=/secure/staging-seed.json \
  node tests/Load/k6/run.mjs --suite checkout --profile baseline
```
To route API calls through the YARP BFF (`/bff/api/v1` with `X-CSRF: 1` and `Origin`), set `USE_BFF=true`.

## Query & Index Tuning Notes (Implemented + Staging `EXPLAIN ANALYZE` Checklist)

### Implemented Zero-Migration Query Tuning (`ORB-070`)
1. **Catalog browse vs. search SQL split (`DapperListingSearchReadRepository.cs`)**: Separated `BrowseBaseCteSql` (`!hasQuery`) from `SearchBaseCteSql` (`hasQuery`) so pure browse queries omit the FTS/`pg_trgm`/`LIKE` `OR` chain and `ts_rank_cd`/`similarity` scoring, preventing Npgsql generic plans from bypassing `ix_products_published_newest` / `ix_products_published_price_*` / `ix_products_published_rating_desc`.
2. **Catalog PDP single round trip (`DapperListingDetailsReadRepository.cs`)**: Combined the 3 sequential queries (`products`, `variants`, `product_media`) into one Dapper `QueryMultipleAsync` batch, eliminating 2 DB round trips per PDP cache miss.

### Telemetry-Gated Staging Index Checklist (Apply Only If `EXPLAIN (ANALYZE, BUFFERS)` Confirms)
1. **Catalog `product_media` primary-image covering index**:
   - The search CTE selects primary media with `ORDER BY pm.is_primary DESC, pm.display_order ASC, pm.id ASC LIMIT 1` per matched product, while `ix_product_media_product_id_display_order` indexes `(product_id, display_order)` only.
   - Expand-only DDL if staging p95 > 120 ms:
     ```sql
     CREATE INDEX CONCURRENTLY ix_product_media_primary_cover
       ON "catalog".product_media (product_id, is_primary DESC, display_order ASC, id ASC)
       INCLUDE (storage_key);
     ```
2. **Catalog `variants` ordering index & ADR-015 trigger**:
   - Add `(product_id, created_at ASC, id ASC)` on `"catalog".variants` if PDP cache-miss variant sorting shows high cost.
   - Re-evaluate ADR-015 if SKU count exceeds 500k or search p95 exceeds 120 ms (Meilisearch/OpenSearch trigger).
3. **Ordering & Inventory checkout soak (`Ordering` + `Inventory` migrations)**:
   - Core hot-path indexes are already in place: `ux_carts_active_buyer`, `ux_idempotency_records_scope_key`, `ux_order_groups_idempotency_key`, `ux_stock_items_sku_id_warehouse_id`, and `ix_reservations_active_expires_at`.
   - During 30-minute soak runs, monitor `ordering.idempotency_records` table growth (verify 24 h expiry cleanup + autovacuum), `outbox_messages` lag in `ordering`/`payments`/`inventory`, and `pg_stat_activity` lock waits on `inventory.stock_items`.

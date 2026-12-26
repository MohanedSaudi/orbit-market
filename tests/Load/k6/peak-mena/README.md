# Orbit Market — k6 R2 MENA Peak Load Suite (`ORB-119`)

| Script | Workload | Default `peak` Target | Automated Gates |
|---|---|---|---|
| `burst-read.js` | Cairo CDN + Redis AR/EN browse/search/PDP | `5k -> 20k RPS` | `read p(95)<150ms`, `http_req_failed==0` (opt. `REQUIRE_CDN_HIT=true` `>70%`) |
| `flash-sale.js` | Sharded-bucket flash-sale drop (`US-INV-03`) | `500 RPS` burst | `checkout p(95)<2000ms`, `flash_oversell_units==0`, `flash_negative_bucket_count==0`, `flash_unexpected_errors==0` |
| `ads-auction.js` | Sponsored slots + search + clicks (`US-ADS-03`) | `1k RPS` | `ads_auction_overhead_ms p(95)<30ms`, `read p(95)<150ms`, `ads_budget_overrun_minor==0`, `ads_wallet_overdraft_minor==0` |
| `checkout-soak-4h.js` | Multi-vendor Egypt checkout soak | `50 checkouts/s`, `4h` | `read p(95)<150ms`, `write p(95)<400ms`, `checkout p(95)<2000ms`, `http_req_failed==0` |

Validate: `node tests/Load/k6/peak-mena/run.mjs --validate`
Stage run: `BASE_URL=https://staging.orbit.market CDN_URL=https://cdn.staging.orbit.market SEED_FILE=/secure/peak-seed.json REQUIRE_CDN_HIT=true node tests/Load/k6/peak-mena/run.mjs --suite all --profile peak`

# Runbook: R2 Ads Billing, Settlement & Placement Operations

- **Scope:** Sponsored product auctions, click billing & fraud filtering, prepaid vendor ad wallets, hourly batched ledger settlement (`AR-07`), and paid homepage/category banner placements (`Orbit.Modules.Ads`).
- **Core Invariants:**
  - Wallet balances and daily campaign budgets are decremented via conditional atomic SQL `UPDATE`s (never negative).
  - Click charging requires a valid single-use click token and server-session deduplication (`ORB-132`); invalid clicks are discarded without charging the wallet.
  - `Ads` never posts per-click `JournalEntry` rows into `Payments`; instead it aggregates spend locally and publishes hourly `AdSpendSettledIntegrationEvent` rollups (`AR-07`).

## 1. Prepaid Ad Wallet Top-Ups & Low-Balance Alerts
- **Endpoints:** `GET /api/v1/ads/stores/{storeId}/wallet`, `POST /api/v1/ads/stores/{storeId}/wallet/top-ups`, `POST /api/v1/ads/stores/{storeId}/wallet/transfers`.
- **Expected Event Flow:** `Payments` publishes `AdTopUpPaidIntegrationEvent` -> `Ads` credits the store wallet idempotently (inbox dedup) and emits `AdWalletToppedUpIntegrationEvent`. When balance drops below threshold, `Ads` emits `AdWalletLowIntegrationEvent` and pauses delivery once exhausted (`CampaignBudgetExhaustedIntegrationEvent`).
- **Troubleshooting a paid top-up not reflected in the wallet:**
  1. Confirm payment capture succeeded in `Payments` and `AdTopUpPaidIntegrationEvent` left the `payments` outbox (`orbit_outbox_oldest_pending_age_seconds <= 30s`).
  2. Check RabbitMQ `ads` consumer queue and `.dlq` for poisoned messages; replay via [DLQ Replay](../dlq-replay.md) after fixing transient faults.
  3. Never manually `UPDATE` wallet balances in SQL—wallet state must stay reconcilable with `AdTopUpPaidIntegrationEvent` and `AdSpendSettledIntegrationEvent`.

## 2. Hourly Ad Spend Ledger Settlement (`ads-settle-ad-spend`)
- **Schedule:** `0 * * * *` UTC on `orbit-worker` (isolated `orbit_jobs` Hangfire DB).
- **Procedure when Ads wallet spend diverges from `Payments` ledger:**
  1. Inspect job `ads-settle-ad-spend` in Hangfire (`/hangfire`) for failures or skipped runs; verify `AdSpendSettledIntegrationEvent` messages were published from the `ads` outbox and consumed by `Payments`.
  2. Cross-check `GET /api/v1/payments/ledger/trial-balance?currency=EGP` (must remain strictly balanced: `totalDebitsMinorUnits === totalCreditsMinorUnits`).
  3. If a batch failed mid-run, trigger `ads-settle-ad-spend` manually from Hangfire (`/hangfire`)—settlement is idempotent per campaign settlement window and inbox-deduplicated in `Payments`.
  4. If a campaign over-settled due to a defect, escalate to Backend + Finance Lead to issue a balanced compensating journal entry (never edit posted ledger rows).

## 3. Auction Serving, Click Fraud & Daily Budget Jobs
- **Endpoints:** `GET /api/v1/ads/sponsored-slots`, `POST /api/v1/ads/clicks`, `PATCH /api/v1/ads/stores/{storeId}/campaigns/{campaignId}/controls` & `/status`.
- **Recurring Jobs:**
  - `ads-daily-budget-reset` (`0 0 * * *` UTC): resets daily spend counters and re-enables eligible campaigns.
  - `ads-refresh-quality-scores` (`0 * * * *` UTC): recomputes CTR/conversion quality scores used in auction ranking.
- **Triage:**
  - **Spike in `InvalidClickDiscardedIntegrationEvent`:** Inspect WAF/Front Door rate-limit logs and `POST /api/v1/ads/clicks` rejection reasons (expired/reused single-use click tokens, duplicate server session, bot UA). Confirm vendor wallets were not charged; tighten Azure Front Door WAF custom rules if under coordinated click-fraud attack.
  - **Active campaigns not serving after midnight UTC:** Check Hangfire `ads-daily-budget-reset` completion and verify store is not suspended (`VendorSuspended` pauses ads) and wallet balance covers minimum CPC bid.
  - **High latency on `/api/v1/ads/sponsored-slots`:** Check Redis availability and `OrbitReadLatencyP95Breach` (`> 150 ms`); Ads auction must degrade gracefully without blocking catalog browse.

## 4. Paid Placement Calendar Bookings & Expiry
- **Endpoints:** `GET /api/v1/ads/placements`, `GET /api/v1/ads/placement-slots`, `GET /api/v1/ads/stores/{storeId}/placements/calendar`, `POST /api/v1/ads/stores/{storeId}/placements/bookings`, `POST .../bookings/{bookingId}/cancel`.
- **Booking Contention / 409 Conflicts:** Placement slots lock the parent `placement_slots` row `FOR UPDATE` before inserting into the GiST exclusion-constrained booking table (`#178`). Repeated `409 Conflict` responses indicate concurrent booking for the same window (expected); check PostgreSQL lock waits only if `5xx` timeouts occur.
- **Stale Active Banners:** Verify `ads-expire-placements` (`*/5 * * * *` UTC) is running in `orbit_jobs` and emitting `PlacementExpiredIntegrationEvent` so expired placements drop from storefront banner queries promptly.

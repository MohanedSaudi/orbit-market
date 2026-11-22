# Sprint plan derived from the backlog

Capacity model: developer attention hours (prompting, reviewing, verifying; the agent writes the code). 20 hours per week, 2-week sprints, 20% buffer, so 32 hours per sprint. Tasks are scheduled in dependency order.

| Sprint | Release | Hours | Tasks | Focus (features) | Stories completed |
|---|---|---|---|---|---|
| S0 | R1 | 18.2 | 17 | Foundations and CI | - |
| S1 | R1 | 31.2 | 21 | Building blocks; Building blocks: messaging and jobs | - |
| S2 | R1 | 30.8 | 22 | Building blocks: messaging and jobs; Observability, edge and BFF | - |
| S3 | R1 | 31.5 | 28 | Observability, edge and BFF; Identity: module setup and contracts; Identity: UserProfiles; Identity: Sessions | US-IAM-01 |
| S4 | R1 | 32.0 | 24 | Identity: Sessions; Identity: Security | US-IAM-03, US-IAM-04 |
| S5 | R1 | 31.8 | 28 | Identity: Security; Identity: Roles; Identity: integrations, jobs, tests; Angular: Identity | US-IAM-02 |
| S6 | R1 | 32.0 | 30 | Angular: Identity; Identity: integrations, jobs, tests; Vendors: module setup and contracts; Vendors: Applications | US-VEN-01, US-VEN-02 |
| S7 | R1 | 31.0 | 30 | Vendors: Stores; Vendors: integrations, jobs, tests; Angular: Vendors; Catalog: module setup and contracts | - |
| S8 | R1 | 31.0 | 30 | Catalog: Categories; Catalog: Products | US-CAT-01 |
| S9 | R1 | 31.2 | 28 | Catalog: Products; Catalog: StoreCopies; Catalog: integrations, jobs, tests; Angular: Catalog | US-CAT-02 |
| S10 | R1 | 30.5 | 22 | Inventory: StockItems; Inventory: Reservations | US-INV-01 |
| S11 | R1 | 31.5 | 25 | Inventory: Reservations; Inventory: integrations, jobs, tests; Angular: Inventory; Pricing: module setup and contracts | US-INV-02 |
| S12 | R1 | 31.2 | 24 | Pricing: PriceLists; Pricing: Engine; Pricing: integrations, jobs, tests; Ordering: module setup and contracts | US-PRC-05 |
| S13 | R1 | 30.2 | 23 | Ordering: Carts; Angular: Storefront; Payments: module setup and contracts; Payments: PaymentIntents | US-CRT-01 |
| S14 | R1 | 31.0 | 19 | Payments: PaymentIntents; Payments: integrations, jobs, tests; Ordering: Checkout | US-PRC-06 |
| S15 | R1 | 32.0 | 28 | Ordering: Checkout; Ordering: Orders | US-ORD-01, US-ORD-02 |
| S16 | R1 | 31.5 | 23 | Ordering: Orders; Ordering: integrations, jobs, tests; Angular: Checkout; Payments: Ledger | US-ORD-03 |
| S17 | R1 | 31.5 | 26 | Payments: Ledger; Payments: integrations, jobs, tests; Fulfillment: module setup and contracts; Fulfillment: Shipments | US-PAY-01 |
| S18 | R1 | 31.2 | 31 | Fulfillment: Shipments; Fulfillment: integrations, jobs, tests; Angular: Fulfillment; Notifications: module setup and contracts | US-RPT-01 |
| S19 | R1 | 30.8 | 23 | Reporting: use-case slices; Reporting: integrations, jobs, tests; Angular: Reporting; Payments: Payouts | US-PAY-04, US-RPT-02 |
| S20 | R1 | 26.8 | 21 | Payments: Payouts; Payments: Reconciliation; Payments: integrations, jobs, tests; Angular: Payments | US-IAM-05, US-PAY-03 |
| S21 | R1 | 12.8 | 9 | F-HARD1 | - |
| S22 | R2 | 30.5 | 19 | Pricing: Coupons; Pricing: Promotions; Pricing: integrations, jobs, tests; Angular: Promotions | - |
| S23 | R2 | 32.0 | 28 | Payments: integrations, jobs, tests; Vendors: plans and tiers; Vendors: Tiers; Ordering: Returns | US-VEN-04, US-VEN-03, US-ORD-05 |
| S24 | R2 | 31.5 | 25 | Ordering: Returns; Fulfillment: Shipments; Inventory: Returns; Payments: Disputes | - |
| S25 | R2 | 31.8 | 28 | Payments: Disputes; Ordering: integrations, jobs, tests; Angular: Returns; Reviews: module setup and contracts | US-INV-03, US-REV-01 |
| S26 | R2 | 30.8 | 27 | Inventory: FlashSales; Ads: module setup and contracts; Ads: Campaigns; Ads: Placements | - |
| S27 | R2 | 32.0 | 25 | Ads: Placements; Ads: Wallet | US-ADS-01 |
| S28 | R2 | 31.5 | 22 | Ads: Wallet; Ads: Auction; Ads: Clicks; Ads: integrations, jobs, tests | US-ADS-02, US-ADS-03, US-ADS-04 |
| S29 | R2 | 10.5 | 8 | Ads: integrations, jobs, tests; Angular: Ads; Identity: integrations, jobs, tests | - |
| S30 | R2 | 5.2 | 4 | Release 2 hardening | - |

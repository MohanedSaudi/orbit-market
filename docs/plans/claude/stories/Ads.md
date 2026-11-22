# Stories: Ads

## US-ADS-01 [R2] As a vendor, I want to book the homepage banner for 7 days, so that I get visibility.

Modules: Ads

- Given an available slot, when I book it, then it is reserved and charged
- Given the slot is already booked, when I try to book it, then I get a conflict response

Tasks:
- ADS-027 Ads: BookPlacement domain behavior and unit tests (STRONG, S27, R2)
- ADS-028 Ads: BookPlacement command, handler, validator (STRONG, S27, R2)
- ADS-029 Ads: BookPlacement endpoint, request and integration test (STANDARD, S27, R2)

## US-ADS-02 [R2] As a vendor, I want a pay-per-click campaign with a bid and a daily budget, so that I control spend.

Modules: Ads, Catalog

- Given a running campaign, when a shopper clicks a sponsored result, then I am charged the second-price amount

Tasks:
- ADS-006 Ads: CreateCampaign domain behavior and unit tests (STANDARD, S26, R2)
- ADS-007 Ads: CreateCampaign command, handler, validator (STANDARD, S26, R2)
- ADS-008 Ads: CreateCampaign endpoint, request and integration test (CHEAP, S26, R2)
- ADS-009 Ads: UpdateBid domain behavior and unit tests (STANDARD, S26, R2)
- ADS-010 Ads: UpdateBid command, handler, validator (STANDARD, S26, R2)
- ADS-011 Ads: UpdateBid endpoint, request and integration test (CHEAP, S26, R2)
- ADS-059 Ads: GetSponsoredSlots query, Dapper SQL, response (STANDARD, S28, R2)
- ADS-060 Ads: GetSponsoredSlots endpoint and test (CHEAP, S28, R2)
- ADS-064 Ads: RecordClick domain behavior and unit tests (STRONG, S28, R2)
- ADS-065 Ads: RecordClick command, handler, validator (STRONG, S28, R2)
- ADS-066 Ads: RecordClick endpoint, request and integration test (STANDARD, S28, R2)

## US-ADS-03 [R2] As a vendor, I want my daily budget never exceeded, so that I am not overcharged.

Modules: Ads

- Given 1 click of budget left, when 50 shoppers click at once, then exactly one click is charged

Tasks:
- ADS-064 Ads: RecordClick domain behavior and unit tests (STRONG, S28, R2)
- ADS-065 Ads: RecordClick command, handler, validator (STRONG, S28, R2)
- ADS-066 Ads: RecordClick endpoint, request and integration test (STANDARD, S28, R2)

## US-ADS-04 [R2] As the platform, I want invalid clicks discarded, so that vendors are not charged for fraud.

Modules: Ads

- Given two clicks from the same session on one ad within the window, when both arrive, then only the first is charged

Tasks:
- ADS-064 Ads: RecordClick domain behavior and unit tests (STRONG, S28, R2)
- ADS-065 Ads: RecordClick command, handler, validator (STRONG, S28, R2)
- ADS-066 Ads: RecordClick endpoint, request and integration test (STANDARD, S28, R2)


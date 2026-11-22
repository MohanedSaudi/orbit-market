# Stories: Payments

## US-IAM-05 [R1] As a vendor owner, I want to be asked for MFA before changing bank details, so that a hijacked session cannot redirect my money.

Modules: Payments, Identity

- Given I signed in with a password only, when I change payout bank details, then I must pass MFA first, and payouts to the new account wait for the cooling-off period

Tasks:
- PAY-056 Payments: ChangeBankDetails domain behavior and unit tests (STRONG, S20, R1)
- PAY-057 Payments: ChangeBankDetails command, handler, validator (STRONG, S20, R1)
- PAY-058 Payments: ChangeBankDetails endpoint, request and integration test (STANDARD, S20, R1)

## US-PAY-01 [R1] As a vendor, I want funds released after the return window, so that I am paid for delivered goods.

Modules: Payments, Ordering

- Given a delivered order, when the return window closes, then escrow is released, commission is charged and my balance is credited

Tasks:
- PAY-031 Payments: ReleaseEscrow domain behavior and unit tests (STRONG, S16, R1)
- PAY-032 Payments: ReleaseEscrow command, handler, validator (STRONG, S17, R1)
- PAY-033 Payments: ReleaseEscrow endpoint, request and integration test (STANDARD, S17, R1)
- PAY-034 Payments: ChargeCommission domain behavior and unit tests (STRONG, S17, R1)
- PAY-035 Payments: ChargeCommission command, handler, validator (STRONG, S17, R1)
- PAY-036 Payments: ChargeCommission endpoint, request and integration test (STANDARD, S17, R1)

## US-PAY-03 [R1] As a finance officer, I want a daily reconciliation, so that discrepancies are caught.

Modules: Payments, Hangfire

- Given yesterday’s provider report, when reconciliation runs, then any difference raises an alert and a ticket

Tasks:
- PAY-066 Payments: RunReconciliation domain behavior and unit tests (STRONG, S20, R1)
- PAY-067 Payments: RunReconciliation command, handler, validator (STANDARD, S20, R1)
- PAY-068 Payments: RunReconciliation endpoint, request and integration test (CHEAP, S20, R1)

## US-PAY-04 [R2] As the company, I want payouts approved by two people, so that one person cannot send money alone.

Modules: Payments

- Given a built batch, when its reviewer tries to approve, then it is refused
- Given a different officer, when approves with step-up MFA, then the batch is sent with an idempotency key

Tasks:
- PAY-047 Payments: BuildPayoutBatch domain behavior and unit tests (STRONG, S19, R1)
- PAY-048 Payments: BuildPayoutBatch command, handler, validator (STANDARD, S19, R1)
- PAY-049 Payments: BuildPayoutBatch endpoint, request and integration test (CHEAP, S19, R1)
- PAY-050 Payments: ApprovePayoutBatch domain behavior and unit tests (STRONG, S19, R1)
- PAY-051 Payments: ApprovePayoutBatch command, handler, validator (STRONG, S19, R1)
- PAY-052 Payments: ApprovePayoutBatch endpoint, request and integration test (STANDARD, S19, R1)
- PAY-053 Payments: SendPayouts domain behavior and unit tests (STRONG, S19, R1)
- PAY-054 Payments: SendPayouts command, handler, validator (STRONG, S19, R1)
- PAY-055 Payments: SendPayouts endpoint, request and integration test (STANDARD, S19, R1)

## US-RPT-02 [R1] As a finance officer, I want a trial balance as of any date, so that I can close the books.

Modules: Payments

- Given any date, when I request the report, then debits equal credits and the numbers come from the ledger

Tasks:
- REP-007 Reporting: FinanceTrialBalance handler, validator, data access (STANDARD, S19, R1)
- REP-008 Reporting: FinanceTrialBalance endpoint and tests (CHEAP, S19, R1)


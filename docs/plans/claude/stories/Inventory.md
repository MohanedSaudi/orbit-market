# Stories: Inventory

## US-INV-01 [R1] As a vendor, I want stock never to go negative, so that I never cancel for stock-outs.

Modules: Inventory

- Given 1 unit left, when 100 buyers check out at once, then exactly one reservation succeeds and 99 receive out-of-stock

Tasks:
- INV-019 Inventory: ReserveStock domain behavior and unit tests (STRONG, S10, R1)
- INV-020 Inventory: ReserveStock command, handler, validator (STRONG, S10, R1)
- INV-021 Inventory: ReserveStock endpoint, request and integration test (STANDARD, S10, R1)

## US-INV-02 [R1] As the platform, I want unpaid reservations to expire after 10 minutes, so that stock returns to sale.

Modules: Inventory, Ordering, Hangfire

- Given an unpaid reservation, when 10 minutes pass, then the stock is available again and the pending order is cancelled

Tasks:
- INV-028 Inventory: ExpireReservations domain behavior and unit tests (STRONG, S11, R1)
- INV-029 Inventory: ExpireReservations command, handler, validator (STRONG, S11, R1)
- INV-030 Inventory: ExpireReservations endpoint, request and integration test (STANDARD, S11, R1)

## US-INV-03 [R2] As the platform, I want a per-buyer limit during flash sales, so that one buyer cannot take all the stock.

Modules: Inventory

- Given a limit of 2 per buyer, when I try to reserve 3, then I get a limit error and nothing is reserved

Tasks:
- INV-049 Inventory: ConfigureFlashSale domain behavior and unit tests (STRONG, S25, R2)
- INV-050 Inventory: ConfigureFlashSale command, handler, validator (STANDARD, S25, R2)
- INV-051 Inventory: ConfigureFlashSale endpoint, request and integration test (CHEAP, S25, R2)


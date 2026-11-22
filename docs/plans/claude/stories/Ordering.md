# Stories: Ordering

## US-CRT-01 [R1] As a guest, I want my cart kept when I sign in, so that I do not lose my selection.

Modules: Ordering

- Given a guest cart with 2 items, when I sign in, then the items merge with my saved cart and prices are refreshed

Tasks:
- ORD-015 Ordering: MergeCart domain behavior and unit tests (STANDARD, S13, R1)
- ORD-016 Ordering: MergeCart command, handler, validator (STANDARD, S13, R1)
- ORD-017 Ordering: MergeCart endpoint, request and integration test (CHEAP, S13, R1)

## US-ORD-01 [R1] As a buyer, I want to pay for items from several vendors in one checkout, so that buying is simple.

Modules: Ordering, Pricing, Inventory, Payments

- Given a valid cart, when I confirm, then one order group with one sub-order per vendor exists, stock is reserved and payment is authorized
- Given I double-click confirm, when both requests arrive, then only one order group exists

Tasks:
- ORD-026 Ordering: StartCheckout domain behavior and unit tests (STRONG, S14, R1)
- ORD-027 Ordering: StartCheckout command, handler, validator (STRONG, S14, R1)
- ORD-028 Ordering: StartCheckout endpoint, request and integration test (STANDARD, S14, R1)
- ORD-029 Ordering: AdvanceCheckout domain behavior and unit tests (STRONG, S14, R1)
- ORD-030 Ordering: AdvanceCheckout command, handler, validator (STRONG, S14, R1)
- ORD-031 Ordering: AdvanceCheckout endpoint, request and integration test (STANDARD, S14, R1)
- ORD-032 Ordering: CompensateCheckout domain behavior and unit tests (STRONG, S14, R1)
- ORD-033 Ordering: CompensateCheckout command, handler, validator (STRONG, S15, R1)
- ORD-034 Ordering: CompensateCheckout endpoint, request and integration test (STANDARD, S15, R1)

## US-ORD-02 [R1] As a buyer, I want to cancel before packing, so that I am not charged for unwanted items.

Modules: Ordering, Payments, Inventory

- Given a Confirmed order, when I cancel, then the authorization is voided, stock is released and I get a confirmation
- Given a Shipped order, when I cancel, then I get 409 with a pointer to the return flow

Tasks:
- ORD-046 Ordering: CancelOrder domain behavior and unit tests (STANDARD, S15, R1)
- ORD-047 Ordering: CancelOrder command, handler, validator (STANDARD, S15, R1)
- ORD-048 Ordering: CancelOrder endpoint, request and integration test (CHEAP, S15, R1)

## US-ORD-03 [R1] As a vendor packer, I want a pick list of confirmed orders, so that I pack efficiently.

Modules: Ordering

- Given confirmed orders, when I open the pick list, then I see only my store’s lines, oldest first

Tasks:
- ORD-062 Ordering: ListVendorPickList query, Dapper SQL, response (STANDARD, S16, R1)
- ORD-063 Ordering: ListVendorPickList endpoint and test (CHEAP, S16, R1)

## US-ORD-05 [R2] As a buyer, I want to return an item within 14 days of delivery, so that I get my money back for faulty goods.

Modules: Ordering, Fulfillment

- Given a delivered order inside the window, when I request a return, then the vendor is notified
- Given the window has closed, when I request a return, then I get ProblemDetails explaining the deadline

Tasks:
- ORD-074 Ordering: RequestReturn domain behavior and unit tests (STANDARD, S23, R2)
- ORD-075 Ordering: RequestReturn command, handler, validator (STANDARD, S23, R2)
- ORD-076 Ordering: RequestReturn endpoint, request and integration test (CHEAP, S23, R2)


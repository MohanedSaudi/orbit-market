# Stories: Catalog

## US-CAT-01 [R1] As a catalog manager, I want to create a product with variants and publish it after moderation, so that buyers can find it.

Modules: Catalog

- Given a draft missing mandatory attributes, when I submit, then I get ProblemDetails listing each violation
- Given an approved product, when it is published, then listing, stock and price entries are created by events

Tasks:
- CAT-017 Catalog: CreateProductDraft domain behavior and unit tests (STANDARD, S8, R1)
- CAT-018 Catalog: CreateProductDraft command, handler, validator (STANDARD, S8, R1)
- CAT-019 Catalog: CreateProductDraft endpoint, request and integration test (CHEAP, S8, R1)
- CAT-023 Catalog: SubmitProduct domain behavior and unit tests (STANDARD, S8, R1)
- CAT-024 Catalog: SubmitProduct command, handler, validator (STANDARD, S8, R1)
- CAT-025 Catalog: SubmitProduct endpoint, request and integration test (CHEAP, S8, R1)
- CAT-026 Catalog: ApproveProduct domain behavior and unit tests (STANDARD, S8, R1)
- CAT-027 Catalog: ApproveProduct command, handler, validator (STANDARD, S8, R1)
- CAT-028 Catalog: ApproveProduct endpoint, request and integration test (CHEAP, S8, R1)

## US-CAT-02 [R1] As a buyer, I want to filter by category, price, brand and rating, so that I find items quickly.

Modules: Catalog, Redis

- Given a large catalog, when I apply filters, then the first page returns in under 150 ms at p95 with keyset pagination

Tasks:
- CAT-037 Catalog: SearchListings query, Dapper SQL, response (STANDARD, S9, R1)
- CAT-038 Catalog: SearchListings endpoint and test (CHEAP, S9, R1)


# Architecture rules

## Principles
1. Modular monolith first: one deployable per role (Api, Worker, Bff), strict module boundaries.
2. Dependencies point inward. Domain depends on nothing except BuildingBlocks.Domain.
3. Each module owns its data: one PostgreSQL schema and one database role per module. No cross-schema SQL, no shared tables, no shared DbContext.
4. CQRS: EF Core on the write side through aggregates, Dapper on the read side with hand-written SQL through IDbConnectionFactory.
5. Cross-module consistency is eventual, through integration events written to the outbox in the same transaction.
6. Everything observable, everything tested, rules enforced by tooling (architecture tests, analyzers), not by review.

## Module anatomy (feature folders in every project)
| Project | Contains | May reference |
|---|---|---|
| Contracts | Public API interface, DTOs, integration events | nothing |
| Domain | Per feature: aggregates, entities, value objects, enums, domain events, errors, repository interfaces | BuildingBlocks.Domain |
| Application | Per feature: commands, queries, handlers, validators, domain event handlers; integration event handlers; public API implementation | Domain, Contracts, BuildingBlocks.Application |
| Infrastructure | EF configuration, repositories, adapters, outbox and inbox configuration, migrations, module DI | Application, Domain |
| Presentation | Minimal API endpoints per feature (actor-facing & signed webhooks only — never expose internal saga, job, or direct ledger-mutation commands over HTTP), request records, policies | Application, Contracts |
Vertical-slice modules (Reviews, Notifications, Reporting): one project, one folder per use case containing endpoint, request, handler, validator and data access. There is no Domain, Application or Infrastructure split, but the same rules apply: reference other modules' Contracts only, use only your own schema, publish and consume integration events through the outbox and inbox, return Result, validate every request and declare a policy on every endpoint. If a slice grows real business rules, promote it to a Clean module.
Forbidden: Application to Infrastructure; Presentation to Domain; a module to another module's non-Contracts project; any use of another module's schema.

## Dispatcher and pipeline (in-house, no MediatR)
Command pipeline order: Tracing, Logging, ExceptionHandling, Authorization, Validation, Idempotency, Transaction (unit of work plus outbox flush), Handler. Query pipeline: Tracing, ExceptionHandling, Authorization, Validation, optional Caching, Handler. Notifications (domain and integration events) can have several handlers.

## Results and errors
Handlers return Result or Result<T>. Error has Code, Description and Type (Validation, NotFound, Conflict, Unauthorized, Forbidden, Failure). Business rule failures are Results, exceptions are for faults. Endpoints map Result to RFC 9457 ProblemDetails with traceId. Validation 400 or 422, NotFound 404, Conflict and concurrency 409, Unauthorized 401, Forbidden 403, rate limit 429.

## Persistence
Strongly typed ids (GUIDv7), value objects mapped as complex properties or converters, xmin concurrency token, timestamptz only, UTC with TimeProvider. Migrations are expand-contract only. Outbox and inbox tables live in each module schema; the Worker publishes with FOR UPDATE SKIP LOCKED and publisher confirms. Standard `(CreatedAt, Id)` indexes in R1; roll out expand-contract monthly partitioning (orders, ledger entries, outbox) in R2 (`ADR-0018`). Hangfire uses a dedicated PostgreSQL database (`orbit_jobs`).

## Communication matrix
| Need | Use |
|---|---|
| Answer needed now (price a cart, reserve stock, store active) | Sync call to the other module's public API interface, with timeout and circuit breaker, never deeper than one hop |
| Something happened | Integration event on RabbitMQ through the outbox |
| Long process across modules | Saga in Ordering (OrderGroup) with compensation |
| Frequently needed foreign data | Small read copy updated by events |
| Reports across modules | Reporting projections; finance reads the ledger through the Payments public API |
Messaging is in-house on RabbitMQ.Client: topic exchange per module, durable quorum queue per consumer, retry queues with exponential delay (1 s, 5 s, 30 s, 2 min, 10 min), dead-letter queue with replay tool, inbox deduplication by event id, envelope with EventId, Type, Version, OccurredAt, CorrelationId, CausationId, TraceParent, AggregateId, AggregateVersion.

## Concurrency
| Problem | Technique |
|---|---|
| Overselling | Conditional atomic UPDATE (reserved plus q WHERE available at least q), check affected rows |
| Lost updates | xmin optimistic concurrency, bounded retry with jitter or 409 |
| Coupon or promotion cap | Counter row with conditional UPDATE, unique (coupon, user) |
| Ad wallet and daily budget | Conditional UPDATE on balance and budget counters |
| Ledger | Append-only entries, balance check in aggregate and database constraint |
| Duplicate messages | Inbox with unique message id |
| Duplicate HTTP commands | Idempotency-Key behavior (key plus payload hash, InProgress and Completed, 24 h TTL) |
| Hot rows in flash sales | Sharded stock buckets |

## Security
- Angular talks to a BFF (YARP plus opaque `__Host-` cookie session, HttpOnly, Secure, SameSite; encrypted OIDC access/refresh tokens live server-side in Redis and never reach the browser). Keycloak with Authorization Code and PKCE.
- Access token 5 minutes, refresh token rotation with reuse detection (reuse revokes the session).
- Immediate logout: logout, session revocation, user suspension, and Keycloak back-channel logout write revoked `sid` and per-user `not-before` to Redis **synchronously** (with `SessionRevoked` written to the outbox for audit/notifications so broker lag never breaches the 5 s SLA). The API checks `sid` and issue time on every request (1 to 2 s local cache). Fail closed for payments and payouts if Redis is down.
- MFA: TOTP and WebAuthn, required for vendors, staff and admins. Step-up (acr and max_age) for payout bank changes, payout approval, password change; API answers 401 with a step-up hint.
- Authorization: default deny, every endpoint declares a policy, resource-based checks (store membership), ids never trusted from the client.
- XSS, CSRF, headers: Angular escaping, strict CSP with nonces, Trusted Types, anti-forgery header, Origin check, HSTS and standard security headers, rate limits on login, OTP and checkout.
- Secrets in a vault, parameterized SQL only, signed and deduplicated webhooks, file upload checks, SBOM and dependency, container and secret scanning in CI.

## Observability
Serilog structured logs with correlation id and PII redaction; OpenTelemetry traces across HTTP and RabbitMQ (traceparent in headers); RED metrics, outbox lag, inbox failures, business KPIs; SLO burn-rate alerts; health checks (liveness, readiness).

## Testing
Unit (domain 90%+), handler and integration with Testcontainers (PostgreSQL, RabbitMQ, Redis, Keycloak), contract tests for public APIs and events, architecture tests, concurrency tests (100 parallel reservations on 1 unit, coupon cap, double checkout, duplicate webhook), security tests (reuse detection, immediate logout, step-up, IDOR, CSRF), k6 load tests (browse, login storm, flash sale, checkout soak), Playwright end to end.

## Conventions
Sealed and internal by default; public only for Contracts and endpoint registration; no static mutable state; TimeProvider and CancellationToken everywhere; no primitive obsession (Money, Quantity, strong ids); methods short and intention-revealing; `.editorconfig` plus analyzers as errors; central package management; Conventional Commits; trunk-based development.

## Technology (pin latest stable at kickoff)
.NET 10 LTS, ASP.NET Core Minimal APIs, EF Core and Npgsql, Dapper, PostgreSQL 18, RabbitMQ.Client, Hangfire (PostgreSQL storage) for jobs, Keycloak 26.x, Redis, YARP, FluentValidation, Polly, OpenTelemetry, Serilog, Aspire, xUnit v3, Testcontainers, NetArchTest or ArchUnitNET, k6, Playwright, Angular (latest stable) as an Nx workspace with three portals (storefront, vendor, admin), GitHub Actions.
Do not use libraries that moved to commercial licences (MediatR, MassTransit, AutoMapper, FluentAssertions 8+).

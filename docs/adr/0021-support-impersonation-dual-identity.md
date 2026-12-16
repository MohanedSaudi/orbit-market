# ADR-0021: Support Impersonation Dual-Identity Token, Fail-Closed Immutable Audit & Defense-in-Depth Guardrails

- **Status:** Accepted
- **Date:** 2026-12-16
- **Task:** ORB-103 (`US-ADM-01`)
- **Scope:** `Orbit.Modules.Identity.Application`, `Orbit.Modules.Identity.Presentation`, `Orbit.Bff`, `Orbit.Api`

## 1. Context

`US-ADM-01` requires Support agents to impersonate a buyer to reproduce issues while enforcing four non-negotiable security invariants:
1. A non-empty justification reason is mandatory before impersonation can start (returning `422 Unprocessable Entity` when absent).
2. Every action taken during impersonation is attributed to **both** identities (`actor_id` = Support agent, `subject_id` = impersonated buyer) in logs, traces, and an immutable audit stream.
3. Sensitive account mutations — specifically **password**, **MFA**, and **bank/payout detail** changes — are strictly blocked during impersonation.
4. Impersonation is strictly time-boxed and never leaks raw tokens or signing secrets to the browser.

## 2. Decisions & Rationale

### 2.1 BFF + API Defense-in-Depth (Option A over BFF-Only Option B)
- **Decision:** Enforce impersonation lifecycle, dual-identity claims, and mutation guardrails in **both** `Orbit.Bff` (`BffImpersonationMiddleware` + `BffImpersonationEndpoints`) and `Orbit.Api` (`ImpersonationMiddleware`), running immediately after `SessionRevocationMiddleware` and before `UseAuthorization()`.
- **Why:**
  - Without API-side projection, forwarding only the Support agent's Keycloak Bearer JWT leaves `HttpContext.User.sub` pointing to the Support agent, so downstream buyer endpoints (`GetMyProfile`, `Ordering`, `Carts`) would read the agent's data instead of the buyer's.
  - Enforcing token verification and mutation guardrails inside `Orbit.Api` guarantees zero-trust defense-in-depth even if an internal caller bypasses YARP.
  - Placing `ImpersonationMiddleware` after `SessionRevocationMiddleware` means suspending or logging out the Support agent revokes active impersonation within <2 seconds via Redis `sid`/`not-before`.

### 2.2 Time-Boxed HMAC-SHA256 Dual-Identity Token Bound to Bearer `sub`
- **Decision:** `Orbit.Bff` stores `ImpersonationContext` inside the Data-Protection-encrypted Redis `AuthenticationTicket` (zero raw JWTs in the browser) and mints a short-lived, non-sliding HMAC-SHA256 JWT (`X-Orbit-Impersonation-Token`) carrying `sub`, `subject_id`, `user_id`, `actor_id`, RFC 8693 `act`, `jti`, and `exp`. `BffBearerTokenTransform` unconditionally strips any browser-supplied `X-Orbit-Impersonation-Token` or `X-Impersonation-*` headers before proxying. `Orbit.Api` validates the HMAC signature, `iss`, `aud`, non-sliding `exp` via `TimeProvider`, and requires `token.actor_id == authenticatedBearerJwt.sub`.
- **Why:** Reuses `Microsoft.IdentityModel.JsonWebTokens` (zero new packages), avoids mutating Keycloak realm token-exchange configuration or corrupting the agent's refresh-token rotation lifecycle, and binds every impersonation token cryptographically to the agent's live Keycloak session.
- **Secret provisioning:** Production/Staging injects the shared ≥32-byte signing key from the secret vault into both `Bff:Impersonation:SigningSecret` (`Orbit.Bff`) and `Security:Impersonation:SigningSecret` (`Orbit.Api`). Outside Development, `Orbit.Bff` fails fast on startup if missing/under-length, and `Orbit.Api` fails closed (`401`) if unconfigured.

### 2.3 Dual-Layer Immutable Audit (PostgreSQL `SecurityIncident` + Outbox and Redis Streams `XADD`)
- **Decision:**
  - **Lifecycle durability (start & stop):** `StartImpersonationCommandHandler` and `StopImpersonationCommandHandler` record immutable `SecurityIncident` entries (`ImpersonationStarted` / `ImpersonationEnded`) in `identity.security_incidents` and transactionally enqueue `SecurityIncidentRaisedIntegrationEvent` to `identity.outbox_messages` — requiring **zero new database migrations**.
  - **Per-request immutable stream:** `Orbit.Bff` appends every impersonated event (`impersonation.started`, `impersonation.request`, `impersonation.mutation_blocked`, `impersonation.expired`, `impersonation.ended`) via Redis Streams `XADD` (`orbit:audit:impersonation`) through an append-only `IImpersonationAuditStream` interface (no update/delete operations).
  - **Fail-closed guarantee:** If appending to `IImpersonationAuditStream` fails during start or an impersonated request, `Orbit.Bff` aborts with `503 Service Unavailable` before forwarding downstream. Every request also emits structured Serilog properties (`actor_id`, `subject_id`, `impersonation_id`) and OpenTelemetry span tags.
- **Why:** Keeps `Orbit.Bff` decoupled from PostgreSQL OLTP, eliminates write contention on high-volume read reproduction, preserves immutable append-only compliance semantics, and allows future SIEM/cold-storage archival via Redis consumer groups (`XREADGROUP`).

### 2.4 Role Eligibility, Buyer-Only Targets & Least-Privilege Downgrade
- **Decision:**
  - **Allowed actors (`IdentityPolicies.SupportImpersonator`):** `Support`, `SupportAgent`, `SeniorSupport`, and `Admin` (reconciling `orbit-realm.json`, `RoleName`, and `PaymentsPolicies`); suspended or inactive actors are blocked (`403`).
  - **Eligible targets:** Buyers only — targets with no `RoleAssignment` or only `RoleName.Buyer`. Targeting `Admin`, `SupportAgent`, `VendorOwner`, or `VendorStaff` returns `403`; targeting self or an anonymized account returns `409`; nested impersonation returns `409`.
  - **Principal downgrade & guardrails:** During impersonation, both BFF and API replace the active principal's roles with `["Buyer"]` only and strip `acr` and `auth_time` claims. In addition to explicit path/method guardrails blocking `POST`/`PUT`/`PATCH`/`DELETE` on password, MFA, bank/payout, account-deletion, session, and role/suspension routes (`403`), stripping `acr`/`auth_time` ensures any Step-Up MFA route also fails closed automatically.

### 2.5 Strict Non-Sliding Time-Box
- **Decision:** Default `15` minutes, hard maximum `30` minutes (`Identity:Impersonation` / `Bff:Impersonation`), enforced via `TimeProvider`. Neither sliding cookie renewal nor OIDC refresh-token rotation extends `ExpiresAt`. Upon expiry, BFF clears the impersonation from the encrypted session ticket, appends `impersonation.expired` to the audit stream, and rejects proxied calls with `401`.

## 3. Consequences & Deferred Follow-Ups
- **Positive:** Zero new NuGet packages, zero database schema migrations, 100% architecture test and OpenAPI/AsyncAPI contract compliance, and end-to-end zero-trust protection.
- **Deferred (R2+):** Optional dual-key zero-downtime secret rotation (`PreviousSigningSecret`), Redis Stream `XREADGROUP` cold-storage archiver to object storage/SIEM, and Admin Portal UI banner/timer consuming `/bff/user` dual-identity fields and `/bff/impersonation/stop`.

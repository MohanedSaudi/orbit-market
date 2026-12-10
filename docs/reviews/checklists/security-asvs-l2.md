# Security checklist (OWASP ASVS Level 2, grouped by topic)
Fill Status (Pass, Fail, Partial, N/A) and Evidence. Use the ASVS version your security team prefers; this list follows its topics.

| Topic | Check | Status | Evidence |
|---|---|---|---|
| Architecture | Threat model exists for login, checkout, payout, webhooks; trust boundaries documented | | |
| Authentication | Passwords never reach our API (Keycloak hosted login); lockout and CAPTCHA; breached-password check; MFA enforced for vendors, staff, admins | | |
| Authentication | Password reset and email change flows are single-use, short-lived, revoke sessions, notify the user | | |
| Session | Cookie is __Host-, HttpOnly, Secure, SameSite; session ids rotate on login and privilege change | | |
| Session | Access token 5 min; refresh rotation and reuse detection tested; immediate logout tested | | |
| Session | Redis revocation check on every API request; fail-closed on sensitive endpoints | | |
| Access control | Default deny; every endpoint has a policy; resource-level checks (store membership, buyer ownership); no IDOR | | |
| Access control | Admin impersonation requires reason and is audited; step-up for payout and bank changes | | |
| Validation | Server-side validation on every command; request records, no over-posting | | |
| Output | CSP with nonces, Trusted Types, no unsafe bypass in Angular, sanitized rich text | | |
| Injection | Parameterized SQL only; no string-built SQL; no dynamic LINQ from input | | |
| CSRF | Anti-forgery header and Origin check on unsafe requests | | |
| Cryptography | Standard algorithms only; keys in a vault or KMS; PII fields encrypted; no secrets in repo or logs | | |
| Errors and logging | ProblemDetails without stack traces; logs redact PII and secrets; auth and money events audited | | |
| Data protection | Encryption in transit everywhere (including internal); backups encrypted; retention and erasure implemented | | |
| Communication | TLS 1.2+; HSTS; secure cookies; internal service credentials per module | | |
| Business logic | Idempotency on money operations; rate limits on login, OTP, checkout; coupon and wallet abuse limits | | |
| Files | Upload type and size checks, malware scan, private storage, signed URLs | | |
| API | Webhooks signed, timestamped and deduplicated; consistent auth for BFF and API; no mass assignment | | |
| Configuration | No default or test credentials; security headers; debug off; dependency and container scanning in CI; SBOM | | |

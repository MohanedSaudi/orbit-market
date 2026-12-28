# Orbit Market

Modular monolith marketplace on **.NET 10 LTS** (Minimal APIs, EF Core writes, Dapper reads, PostgreSQL 18, RabbitMQ, Redis, Hangfire, Keycloak, Aspire) and **Angular Nx** (`web/orbit-web`: storefront, vendor-portal, admin-portal, Arabic RTL + English).

- Build & format: `dotnet restore --locked-mode && dotnet format --verify-no-changes && dotnet build -warnaserror`
- Tests & local gate: `dotnet test --filter "Category!=Integration" --minimum-expected-tests 1` | `node scripts/verify-pr.mjs`
- Frontend: `pnpm --dir web/orbit-web nx affected -t lint test build`
- Docs: `AGENTS.md` | `docs/spec/README.md` | `docs/spec/07-decisions.md` | `docs/adr/`

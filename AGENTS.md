# Orbit Market: agent instructions

## What this repo is
A modular monolith marketplace (.NET, Angular). The specification is in docs/spec/.
Always read docs/spec/00-overview.md and docs/spec/01-architecture-rules.md first.
Then read ONLY the module file you are working on (docs/spec/modules/<Module>.md) and the
specific spec files the task needs (stories, events, flows). Do not read the whole docs folder.
docs/spec/README.md lists every file.

## Stack (do not change without asking)
.NET 10 LTS, ASP.NET Core Minimal APIs, EF Core (writes), Dapper (reads), PostgreSQL,
RabbitMQ.Client, Hangfire, Keycloak, Redis, xUnit v3, Testcontainers, Angular workspace.
Central package management in Directory.Packages.props.
Never add a NuGet or npm package without asking.
Never use MediatR, MassTransit, AutoMapper or FluentAssertions.

## Architecture rules (enforced by tests/Orbit.ArchitectureTests)
- Each Clean module has Contracts, Domain, Application, Infrastructure, Presentation projects.
  Vertical-slice modules: Reviews, Notifications, Reporting.
- Dependencies point inward. Domain references only BuildingBlocks.Domain.
  Application never references Infrastructure. Presentation never references Domain.
- A module may reference another module's Contracts project only.
- One PostgreSQL schema per module. Never query another module's schema.
- Folders are by feature (Orders/, Carts/), never by type (no Entities/ or Enums/ folders).
- Commands and queries are separate. Writes: EF Core through aggregates.
  Reads: Dapper SQL through IDbConnectionFactory.
- Cross-module effects happen through integration events written to the outbox
  in the same transaction as the change.

## Code rules
- Business rule failures return Result or Result<T> with an Error. Exceptions only for faults.
- Aggregates: private setters, factory methods, reference other aggregates by id only.
- Use TimeProvider, never DateTime.UtcNow. Every async method takes a CancellationToken.
- Classes are sealed and internal by default. Public only in Contracts and endpoint registration.
- Money uses the Money value object. Ids are strongly typed GUIDv7.
- Every endpoint declares an authorization policy and a validator. Errors map to ProblemDetails.
- No secrets in code. No string-built SQL, use parameters.

## Frontend (Angular workspace in web/orbit-web, rules in docs/spec/08-frontend-rules.md)
- Standalone components, signals, OnPush. Three apps (storefront, vendor-portal, admin-portal) share libs.
- HTTP only in data-access libs, always through the BFF. Arabic (RTL) and English from the start.
- Commands: pnpm nx affected -t lint test build, and pnpm nx format:check.

## Commands
- Build: dotnet build -warnaserror
- Fast tests: dotnet test --filter "Category!=Integration"
- All tests: dotnet test
- Format: dotnet format
- Web: pnpm nx test and pnpm nx lint

## How to work
1. For any non-trivial task write a short plan in docs/plans/<task>.md first and wait for approval.
2. Work in small steps: one use case or one building block at a time. Keep diffs small.
3. Write the test first for domain logic and concurrency rules.
4. Before finishing run build, format and tests, fix everything, and report results honestly.
5. If the spec is unclear or two rules conflict, stop and ask. Do not invent business rules.
6. Do not edit applied migrations, generated files, or files outside the task scope.
   Do not run destructive git or database commands.
7. Record a new decision as docs/adr/NNNN-title.md (initial decisions are in docs/spec/07-decisions.md).
   When a decision changes, update the matching spec file too.
8. Never commit, push, merge or switch branches. The developer does that after review.
9. After all build, format, and test checks pass on a task card:
   - Save a completion report in `docs/plans/reports/<TASK-ID>.md` (summary of changes, invariants/decisions, changed files, verification/coverage results).
   - Mark the task done by running `node scripts/mark-done.mjs <TASK-ID>` (updates `docs/plans/done.txt` and previews the next unblocked task).
   - Output the script command (`node scripts/next-task.mjs`) and the ready-to-paste prompt + task card for the next unblocked task.

## Cost & model discipline (every chat)
- Pre-flight first: before editing files on any task, state in <=6 lines: what the task will do, exact files to create/change, tests to write first, and required model tier (`CHEAP` | `STANDARD` | `STRONG` per `docs/plans/gemini/model-routing.md`). Flag immediately if the active model looks over- or under-powered.
- Minimal context: read ONLY files listed in the task card's `Read only` (<=3 files) plus directly referenced code. Never scan the whole repo or `docs/spec/`.
- Single-session scope: keep hand-authored changes <=300 LOC and touch only files under `Create or change`. Use CLI generators (`dotnet new`, `dotnet ef`, `pnpm nx g`) instead of hand-typing boilerplate.
- Zero-token gates first: run `dotnet format --verify-no-changes`, `dotnet build -warnaserror`, and `dotnet test` (or `node scripts/verify-pr.mjs`) to catch errors deterministically before asking for review.
- Two-strike stop: if the same build/test failure happens twice, STOP and report the exact error and what was tried so the developer can escalate in a fresh chat. Never loop.

## Definition of done
Zero build warnings, tests added and passing, architecture tests pass,
logs, metrics and traces added for new paths, docs updated.

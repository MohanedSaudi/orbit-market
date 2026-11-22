# Orbit Market: agent instructions

## What this repo is
A modular monolith marketplace (.NET, Angular). The specification is in docs/spec/.
Read docs/spec/00-overview.md first, then ONLY the module file you are working on.
Do not read the whole docs folder.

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
7. When you change a decision, update the matching docs/spec or docs/adr file.

## Definition of done
Zero build warnings, tests added and passing, architecture tests pass,
logs, metrics and traces added for new paths, docs updated.

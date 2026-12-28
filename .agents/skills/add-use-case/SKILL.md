---
name: add-use-case
description: Add a command or query use case to an existing Orbit module following project conventions. Use when asked to implement a user story, endpoint or handler.
---
# Add a use case

1. Read docs/spec/modules/<module>.md and the matching story in docs/spec/04-user-stories.md.
2. Decide: command (changes state) or query (reads data).
3. Domain: add or extend behavior on the aggregate and return Result.
   Add errors to <Aggregate>Errors.cs. Add a domain event only if another module must react.
4. Application: create folder <Feature>/<UseCase>/ with Command or Query, Handler,
   Validator (commands) or Response (queries).
   Commands that must not repeat implement IIdempotentCommand.
5. Infrastructure: EF configuration or repository changes, and an expand-contract migration (`dotnet ef migrations add <Name> --project src/Modules/<Module>/Orbit.Modules.<Module>.Infrastructure --startup-project src/Bootstrap/Orbit.Api`).
   Queries use Dapper SQL on this module's schema only.
6. Presentation: endpoint inside the feature folder with a policy and a request record.
   Map Result to ProblemDetails.
7. Tests: domain unit tests first, then a handler test with Testcontainers,
   then endpoint tests for success, validation, authorization and idempotency.
8. Integration events: define immutable event records in `<Module>.Contracts/IntegrationEvents/`, map in the module outbox mapper, register in `IntegrationEventTypeRegistry`, and align with `docs/spec/05-events-and-contracts.md`.
9. Run build and tests, then summarize the change and any open questions.

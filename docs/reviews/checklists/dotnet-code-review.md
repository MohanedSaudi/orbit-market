# .NET code review checklist
| Topic | Check |
|---|---|
| Async | No .Result or .Wait, no async void, CancellationToken passed through |
| Errors | Business failures as Result; exceptions only for faults; no catch-all that hides errors; errors logged once with context |
| EF Core | Tracking only where needed, no N+1, SaveChanges once per unit of work, concurrency token on aggregates, no lazy loading |
| Dapper | Parameters only, explicit columns, bounded results, own schema |
| Transactions | One transaction per command, outbox and inbox inside it, no network call while holding a transaction unless justified |
| Concurrency | Shared state is thread-safe; singletons hold no per-request data; no captive scoped dependencies |
| Time and money | TimeProvider, DateTimeOffset UTC, decimal or Money type, explicit rounding, currency checks |
| DI and config | Options validated at startup, secrets not in appsettings, lifetimes correct |
| HTTP | IHttpClientFactory, timeouts, resilience pipeline |
| Background work | BackgroundService catches and logs, honors the stopping token, no fire-and-forget |
| Security | Authorization policy on every endpoint, no sensitive data in logs, no unvalidated redirects |
| Domain | Aggregates protect invariants, no public setters, no anemic handlers |
| Globalization | Culture-invariant parsing and formatting for data; Arabic and English text handled |
| Tests | Behavior tested, failure paths tested, no sleeps, deterministic time |

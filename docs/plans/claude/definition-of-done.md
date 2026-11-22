# Definition of Done
- Acceptance criteria automated and green. Tests written first for domain logic.
- dotnet build -warnaserror, dotnet format --verify-no-changes and all tests pass. Architecture tests pass.
- No new packages unless approved. No disabled analyzers or tests.
- Logs, metrics and traces added for new paths. Public contracts and AsyncAPI updated when events change.
- Security: policy on every endpoint, no secrets, parameterized SQL.
- Spec or ADR updated if a decision changed.

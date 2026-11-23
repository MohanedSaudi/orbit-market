# Architecture Tests (`tests/Orbit.ArchitectureTests`)

## Goal
Implement automated architecture tests in `tests/Orbit.ArchitectureTests` using `TngTech.ArchUnitNET` (0.13.5, Apache-2.0) to enforce layer dependencies, module boundaries, feature-folder structure, and code conventions across `src/`. Tests must pass on the empty skeleton, and we will verify enforcement with a deliberate violation (show failure, then remove it).

## Proposed package addition (requires approval)
- `TngTech.ArchUnitNET` `0.13.5` in `Directory.Packages.props` and `tests/Orbit.ArchitectureTests/Orbit.ArchitectureTests.csproj` (core package only, avoiding `xunit.v3.assert` transitive version conflicts with `xunit.v3` 4.0.3; assertions via a small xUnit helper).

## Files to create or change
- `Directory.Packages.props` — add `TngTech.ArchUnitNET` `0.13.5`.
- `tests/Orbit.ArchitectureTests/Orbit.ArchitectureTests.csproj` — add package reference and project references to `src/BuildingBlocks/*` (excluding `Testing`) so assemblies build before test runs; regenerate `packages.lock.json`.
- `tests/Orbit.ArchitectureTests/ArchitectureFixture.cs` — discovers all `src/**/*.csproj` files, loads compiled `src/` assemblies (including future `src/Modules/*` automatically), builds the `ArchUnitNET` `Architecture`, and provides `CheckRule` xUnit assertion helper.
- `tests/Orbit.ArchitectureTests/LayerDependencyTests.cs` — layer dependency rules (both `.csproj` references and `ArchUnitNET` type dependencies).
- `tests/Orbit.ArchitectureTests/ModuleBoundaryTests.cs` — cross-module `Contracts`-only rule (Clean and vertical-slice modules).
- `tests/Orbit.ArchitectureTests/NamingConventionTests.cs` — no `Entities`/`Enums` folders or namespaces; concrete classes must be `sealed`.
- `tests/Orbit.ArchitectureTests/CodeRulesTests.cs` — no `DateTime.UtcNow`; every `async` method accepts a `CancellationToken`.
- Keep `tests/Orbit.ArchitectureTests/SmokeTests.cs` (or remove if redundant—keeping avoids unrelated churn).

## Tests to write
1. `Domain_ShouldOnlyReference_BuildingBlocksDomain` — `Orbit.BuildingBlocks.Domain` references no `Orbit.*` projects/packages; `Orbit.Modules.<M>.Domain` references only `Orbit.BuildingBlocks.Domain` (no infra/web packages or other Orbit assemblies).
2. `Application_ShouldNotReference_Infrastructure` — neither `.csproj` nor types in `*.Application` depend on `*.Infrastructure`.
3. `Presentation_ShouldNotReference_Domain` — neither `.csproj` nor types in `*.Presentation` depend on `*.Domain`.
4. `Modules_ShouldOnlyReference_OtherModulesContracts` — any `Orbit.Modules.<A>.*` (or vertical slice `Orbit.Modules.<A>`) referencing `Orbit.Modules.<B>.*` (`A != B`) may only reference `Orbit.Modules.<B>.Contracts`.
5. `SourceTree_ShouldNotContain_EntitiesOrEnumsFoldersOrNamespaces` — scans `src/` directories (excluding `bin`/`obj`) and type namespaces.
6. `ConcreteClasses_ShouldBeSealed` — non-abstract, non-static, non-compiler-generated classes/records in `src/` must be `sealed` (excluding top-level `Program` and EF migrations).
7. `ProductionCode_ShouldNotCall_DateTimeUtcNow` — IL/Cecil scan across `src/` assemblies forbidding `System.DateTime::get_UtcNow`.
8. `AsyncMethods_ShouldAccept_CancellationToken` — methods with `[AsyncStateMachine]` or returning `Task`/`ValueTask`/`IAsyncEnumerable` must take a `CancellationToken` (excluding compiler-generated methods, `Main`, `DisposeAsync`, `MoveNextAsync`, and overrides of external signatures without `CancellationToken`).
9. Deliberate-violation verification: temporarily add a violating class/reference in `src/`, run `dotnet test` to demonstrate failure, remove it, then run `dotnet build -warnaserror`, `dotnet format --verify-no-changes`, and `dotnet test`.

## Risks
- Empty assemblies in the current skeleton have zero user types; `ArchUnitNET` rules fail on empty sets unless `.WithoutRequiringPositiveResults()` is used, and `.csproj` inspection ensures project-reference rules still enforce on empty projects.
- Dynamic assembly loading for future `src/Modules/*` assumes solution build (`dotnet build` / `dotnet test`) has compiled those projects for the active configuration (`Debug`/`Release`).
- `RestorePackagesWithLockFile=true` + `CentralPackageTransitivePinningEnabled=true` may require updating `packages.lock.json` cleanly during `dotnet restore`.

## Open questions
1. Approve adding `TngTech.ArchUnitNET` `0.13.5` (rather than `NetArchTest.Rules` `1.3.2`, which lacks method-signature and IL call inspection)?
2. For rule 7 (no `DateTime.UtcNow`), should we also forbid `DateTime.Now`, `DateTimeOffset.UtcNow`, and `DateTimeOffset.Now`, or strictly `DateTime.UtcNow`?
3. Should `Orbit.ArchitectureTests` also reference `src/Bootstrap/*` or scan `src/` outputs dynamically (with `BuildingBlocks` referenced directly)?

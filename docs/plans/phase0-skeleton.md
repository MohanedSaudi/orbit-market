# Phase 0: Solution Skeleton

## Goal
Create the compiling .NET 10 solution skeleton (`Orbit.slnx`) with root build/CPM/lockfile configuration, empty Bootstrap and BuildingBlocks projects under `src/`, and `tests/Orbit.ArchitectureTests` using `dotnet new` and `dotnet sln`. No modules; keep existing `.gitignore`; no git commit/push.

## Approved decisions
- Physical layout: `src/Bootstrap/*`, `src/BuildingBlocks/*`, `tests/Orbit.ArchitectureTests` (solution folders: `Bootstrap`, `BuildingBlocks`, `tests`).
- Lock files & transitive pinning: `RestorePackagesWithLockFile=true` (`Directory.Build.props`) and `CentralPackageTransitivePinningEnabled=true` (`Directory.Packages.props`); commit/keep generated `packages.lock.json`.
- `global.json`: `sdk.version = 10.0.100`, `rollForward = latestFeature`, `test.runner = Microsoft.Testing.Platform` (required by .NET 10 SDK + `xunit.v3` 4.x MTP v2).
- `Orbit.AppHost`: zero-package console placeholder with comment `// TODO Phase 2: replace with the Aspire AppHost`.
- Architecture test library: deferred to next task.
- Approved packages (`Directory.Packages.props`): `Microsoft.Extensions.Hosting` (10.0.15, latest .NET 10 LTS stable), `Microsoft.NET.Test.Sdk` (18.12.0), `xunit.v3` (4.0.3), `xunit.runner.visualstudio` (4.0.1), `coverlet.collector` (10.1.1).

## Files to create or change
Root (via `dotnet new`, then minimal edits; keep existing `.gitignore`):
- `Orbit.slnx` (`dotnet new sln -n Orbit --format slnx`)
- `global.json` (`dotnet new globaljson --sdk-version 10.0.100 --roll-forward latestFeature`)
- `nuget.config` (`dotnet new nugetconfig`, nuget.org source with `<clear />`)
- `Directory.Build.props` (`dotnet new buildprops`: `net10.0`, `Nullable=enable`, `ImplicitUsings=enable`, `TreatWarningsAsErrors=true`, `AnalysisLevel=latest-recommended`, `EnforceCodeStyleInBuild=true`, `Deterministic=true`, `RestorePackagesWithLockFile=true`)
- `Directory.Build.targets` (`dotnet new buildtargets`)
- `Directory.Packages.props` (`dotnet new packagesprops`: `ManagePackageVersionsCentrally=true`, `CentralPackageTransitivePinningEnabled=true`, approved package versions)
- `.editorconfig` (`dotnet new editorconfig`, file-scoped namespaces and Orbit C# conventions)

Bootstrap (`src/Bootstrap/*`, solution folder `Bootstrap`):
- `src/Bootstrap/Orbit.AppHost` (`dotnet new console`, zero-package placeholder with TODO comment)
- `src/Bootstrap/Orbit.ServiceDefaults` (`dotnet new classlib`, remove `Class1.cs`)
- `src/Bootstrap/Orbit.Api` (`dotnet new web`)
- `src/Bootstrap/Orbit.Worker` (`dotnet new worker`)
- `src/Bootstrap/Orbit.Bff` (`dotnet new web`)

BuildingBlocks (`src/BuildingBlocks/*`, solution folder `BuildingBlocks`, `dotnet new classlib`, remove `Class1.cs`):
- `src/BuildingBlocks/Orbit.BuildingBlocks.Domain`
- `src/BuildingBlocks/Orbit.BuildingBlocks.Application` (references `Domain`)
- `src/BuildingBlocks/Orbit.BuildingBlocks.Infrastructure` (references `Application`, `Domain`)
- `src/BuildingBlocks/Orbit.BuildingBlocks.Presentation` (references `Application`)
- `src/BuildingBlocks/Orbit.BuildingBlocks.Testing`

Tests (`tests/`, solution folder `tests`):
- `tests/Orbit.ArchitectureTests` (`dotnet new xunit`, adapted to `xunit.v3` + `<OutputType>Exe</OutputType>` since `xunit3` template is not installed locally)

Generated `packages.lock.json` files per project with package/SDK restore graph, and clean `.csproj` files delegating common properties and package versions to `Directory.Build.props` / `Directory.Packages.props`.

## Tests to write
- `tests/Orbit.ArchitectureTests/SmokeTests.cs`: minimal xUnit v3 `[Fact]` verifying test discovery and execution with zero warnings.
- Verification: `dotnet restore`, `dotnet build -warnaserror`, `dotnet format --verify-no-changes`, `dotnet test`.

## Risks
- `dotnet new xunit` scaffolds xUnit v2; adapting to `xunit.v3` (4.0.3, MTP v2) requires `<OutputType>Exe</OutputType>` and compatible runner/SDK configuration so `dotnet test` discovers and runs tests.
- `TreatWarningsAsErrors=true` + `AnalysisLevel=latest-recommended` + `EnforceCodeStyleInBuild=true` may flag template-generated `Worker.cs`/`Program.cs`; clean up entry points so build and `dotnet format` pass with zero warnings.

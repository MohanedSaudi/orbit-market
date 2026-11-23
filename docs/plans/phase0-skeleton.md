# Phase 0: Solution Skeleton

## Goal
Create the compiling .NET 10 solution skeleton (`Orbit.slnx`) with root build/CPM configuration, empty Bootstrap and BuildingBlocks projects, and `tests/Orbit.ArchitectureTests` using `dotnet new` and `dotnet sln` commands. No modules; keep existing `.gitignore`; no git commit/push.

## Files to create or change
Root (via `dotnet new`, then minimal edits; keep existing `.gitignore`):
- `Orbit.slnx` (`dotnet new sln -n Orbit --format slnx`)
- `global.json` (`dotnet new globaljson --sdk-version 10.0.404 --roll-forward latestFeature`)
- `nuget.config` (`dotnet new nugetconfig`, nuget.org source with `<clear />`)
- `Directory.Build.props` (`dotnet new buildprops`: `net10.0`, `Nullable=enable`, `ImplicitUsings=enable`, `TreatWarningsAsErrors=true`, `AnalysisLevel=latest-recommended`, `EnforceCodeStyleInBuild=true`, `Deterministic=true`)
- `Directory.Build.targets` (`dotnet new buildtargets`)
- `Directory.Packages.props` (`dotnet new packagesprops`: `ManagePackageVersionsCentrally=true` + approved package versions)
- `.editorconfig` (`dotnet new editorconfig`, file-scoped namespaces and Orbit C# conventions)

Bootstrap (`dotnet sln Orbit.slnx add ... --solution-folder Bootstrap`):
- `Bootstrap/Orbit.AppHost` (`dotnet new console` placeholder; Aspire templates are not installed locally)
- `Bootstrap/Orbit.ServiceDefaults` (`dotnet new classlib`, remove `Class1.cs`)
- `Bootstrap/Orbit.Api` (`dotnet new web`)
- `Bootstrap/Orbit.Worker` (`dotnet new worker`)
- `Bootstrap/Orbit.Bff` (`dotnet new web`)

BuildingBlocks (`dotnet sln Orbit.slnx add ... --solution-folder BuildingBlocks`, `dotnet new classlib`, remove `Class1.cs`):
- `BuildingBlocks/Orbit.BuildingBlocks.Domain`
- `BuildingBlocks/Orbit.BuildingBlocks.Application` (references `Domain`)
- `BuildingBlocks/Orbit.BuildingBlocks.Infrastructure` (references `Application`, `Domain`)
- `BuildingBlocks/Orbit.BuildingBlocks.Presentation` (references `Application`)
- `BuildingBlocks/Orbit.BuildingBlocks.Testing`

Tests (`dotnet sln Orbit.slnx add ... --solution-folder tests`):
- `tests/Orbit.ArchitectureTests` (`dotnet new xunit`, adjusted for CPM & xUnit v3)

Strip redundant `<TargetFramework>`, `<Nullable>`, `<ImplicitUsings>`, and inline `Version` attributes from generated `.csproj` files so `Directory.Build.props` and `Directory.Packages.props` remain the single source of truth.

## Tests to write
- `tests/Orbit.ArchitectureTests/SmokeTests.cs`: minimal placeholder xUnit v3 `[Fact]` verifying the test host discovers and runs tests cleanly with zero warnings (real architecture rules follow in the next step).
- Verification: `dotnet build -warnaserror`, `dotnet format --verify-no-changes`, `dotnet test`.

## Risks
- `dotnet new xunit` scaffolds xUnit v2; upgrading to xUnit v3 (`xunit.v3`) requires replacing the template package and aligning `xunit.runner.visualstudio` + `Microsoft.NET.Test.Sdk`.
- `dotnet new` triggers restore before `Directory.Packages.props` has versions; pass `--no-restore` during scaffolding, then restore once CPM is configured.
- `TreatWarningsAsErrors=true` + `AnalysisLevel=latest-recommended` may flag template-generated `Worker.cs`/`Program.cs`; keep entry points minimal and analyzer-clean.

## Open questions (approval needed before adding NuGet packages)
1. **NuGet packages in `Directory.Packages.props`**: Approve adding `Microsoft.Extensions.Hosting` (for `Orbit.Worker`), `Microsoft.NET.Test.Sdk`, `xunit.v3`, `xunit.runner.visualstudio`, and `coverlet.collector` (for `Orbit.ArchitectureTests`)?
2. **`Orbit.AppHost`**: Keep as a zero-package `console` placeholder for Phase 0 (recommended), or configure Aspire (`Aspire.AppHost.Sdk` / `Aspire.Hosting.AppHost`) now?
3. **Architecture test library**: Defer adding `NetArchTest.Rules` or `TngTech.ArchUnitNET.xUnit` to the next step (recommended), or add one now (and which)?
4. **`global.json` SDK version**: Pin `10.0.404` (`latestFeature`) matching this machine, or `10.0.100` (`latestFeature`) for broader compatibility?

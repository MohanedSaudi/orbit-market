---
name: new-module
description: Create a new Orbit module (five projects or one vertical slice project) with the standard folder layout, registration and tests. Use only when a new module is requested.
---
# New module

1. Read docs/spec/05-solution-tree.md for the module's exact files and docs/spec/modules/<module>.md.
2. Create projects with dotnet new classlib and dotnet sln add.
   Names: Orbit.Modules.<Name>.Contracts, .Domain, .Application, .Infrastructure, .Presentation.
3. Set project references exactly as in docs/spec/01-architecture-rules.md. Nothing else.
4. Add <Name>DbContext with HasDefaultSchema("<name>") and the initial migration.
5. Add <Name>Module.cs (DI registration) and register it in Orbit.Api and Orbit.Worker.
6. Add unit, integration and contract test projects.
7. Run the architecture tests. They must pass before you continue.

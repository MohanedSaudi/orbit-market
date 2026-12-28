using System.Text.RegularExpressions;

using ArchUnitNET.Fluent;

using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace Orbit.ArchitectureTests;

[Collection(ArchitectureTestSuite.Name)]
public sealed class ModuleBoundaryTests(ArchitectureFixture fixture)
{
    [Fact]
    public void Modules_ShouldOnlyReference_OtherModulesContracts()
    {
        List<string> violations = [];

        foreach (SourceProject project in fixture.SourceProjects)
        {
            if (!ArchitectureFixture.TryParseModule(project.Name, out string sourceModule, out _))
            {
                continue;
            }

            foreach (string reference in project.ProjectReferences)
            {
                if (!ArchitectureFixture.TryParseModule(reference, out string targetModule, out string? targetLayer))
                {
                    continue;
                }

                if (string.Equals(sourceModule, targetModule, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!string.Equals(targetLayer, "Contracts", StringComparison.Ordinal))
                {
                    violations.Add($"{project.Name} references non-Contracts project {reference} of module {targetModule}");
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));

        foreach (var assembly in fixture.ProductionAssemblies)
        {
            string? assemblyName = assembly.GetName().Name;
            if (assemblyName is null || !ArchitectureFixture.TryParseModule(assemblyName, out string sourceModule, out _))
            {
                continue;
            }

            string escapedSource = Regex.Escape(sourceModule);
            string forbiddenPattern = $@"^Orbit\.Modules\.(?!{escapedSource}(?:\.|,|$))[^.,]+(?:\.(?!Contracts(?:,|$))[^,]+)?(?:,|$)";

            IArchRule rule = Types()
                .That().ResideInAssembly(assembly)
                .Should().NotDependOnAnyTypesThat().ResideInAssemblyMatching(forbiddenPattern)
                .WithoutRequiringPositiveResults();

            fixture.CheckRule(rule);
        }
    }

    [Fact]
    public void VerticalSliceModules_ShouldOnlyReference_OtherModulesContracts()
    {
        Assert.Empty(FindVerticalSliceViolations(fixture.SourceProjects));
        SourceProject bad = new("Orbit.Modules.Reviews", "Reviews.csproj", "Reviews.csproj", ["Orbit.Modules.Ordering.Application"], []);
        Assert.Contains("Orbit.Modules.Ordering.Application", Assert.Single(FindVerticalSliceViolations([bad])), StringComparison.Ordinal);
    }

    internal static IReadOnlyList<string> FindVerticalSliceViolations(IEnumerable<SourceProject> projects) =>
    [
        .. from p in projects
           where ArchitectureFixture.TryParseModule(p.Name, out string src, out string? layer) && layer is null && src is "Reviews" or "Notifications" or "Reporting"
           from r in p.ProjectReferences
           where ArchitectureFixture.TryParseModule(r, out string dst, out string? dstLayer)
                 && !string.Equals(p.Name["Orbit.Modules.".Length..], dst, StringComparison.Ordinal) && !string.Equals(dstLayer, "Contracts", StringComparison.Ordinal)
           select $"Vertical-slice {p.Name} references non-Contracts project {r}",
    ];
}

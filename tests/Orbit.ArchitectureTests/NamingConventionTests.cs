using System.CodeDom.Compiler;
using System.Runtime.CompilerServices;

using ArchUnitNET.Domain;
using ArchUnitNET.Domain.Extensions;
using ArchUnitNET.Fluent;

using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace Orbit.ArchitectureTests;

[Collection(ArchitectureTestSuite.Name)]
public sealed class NamingConventionTests(ArchitectureFixture fixture)
{
    private static readonly HashSet<string> ForbiddenFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Entities",
        "Enums",
    };

    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin",
        "obj",
        ".git",
    };

    [Fact]
    public void SourceTree_ShouldNotContain_EntitiesOrEnumsFoldersOrNamespaces()
    {
        string srcRoot = Path.Combine(fixture.RepositoryRoot, "src");
        List<string> forbiddenFolders = [];

        CollectForbiddenFolders(srcRoot, srcRoot, forbiddenFolders);

        Assert.True(
            forbiddenFolders.Count == 0,
            "Forbidden type-based folders found under src/:" + Environment.NewLine + string.Join(Environment.NewLine, forbiddenFolders));

        IArchRule namespaceRule = Types()
            .Should().NotResideInNamespaceMatching(@"(^|\.)(Entities|Enums)(\.|$)")
            .WithoutRequiringPositiveResults();

        fixture.CheckRule(namespaceRule);
    }

    [Fact]
    public void ConcreteClasses_ShouldBeSealed()
    {
        HashSet<string> baseTypesWithSameAssemblySubtypes =
        [
            .. from candidate in fixture.Architecture.Classes
               from inherited in candidate.InheritedClasses
               where string.Equals(candidate.Assembly.FullName, inherited.Assembly.FullName, StringComparison.Ordinal)
               select inherited.FullName,
        ];

        IArchRule rule = Classes()
            .That().AreNotAbstract()
            .And().DoNotHaveName("Program")
            .And().DoNotHaveNameMatching(@"^<")
            .And().DoNotHaveAnyAttributes(typeof(CompilerGeneratedAttribute), typeof(GeneratedCodeAttribute))
            .And().DoNotResideInNamespaceMatching(@"(^|\.)Migrations(\.|$)")
            .Should().FollowCustomCondition(
                type => type.IsSealed == true
                        || IsEfMigrationType(type)
                        || IsClosedHierarchyBase(type, baseTypesWithSameAssemblySubtypes),
                "be sealed",
                "is not sealed")
            .WithoutRequiringPositiveResults();

        fixture.CheckRule(rule);
    }

    private static bool IsClosedHierarchyBase(Class type, HashSet<string> baseTypesWithSameAssemblySubtypes)
    {
        if (!baseTypesWithSameAssemblySubtypes.Contains(type.FullName))
        {
            return false;
        }

        MethodMember[] constructors = [.. type.GetConstructors()];
        return constructors.Length > 0 && constructors.All(ctor =>
            ctor.Visibility is Visibility.Private or Visibility.PrivateProtected);
    }

    private static bool IsEfMigrationType(Class type) =>
        type.InheritedClasses.Any(baseType =>
            string.Equals(baseType.FullName, "Microsoft.EntityFrameworkCore.Migrations.Migration", StringComparison.Ordinal) ||
            string.Equals(baseType.FullName, "Microsoft.EntityFrameworkCore.Infrastructure.ModelSnapshot", StringComparison.Ordinal));

    private static void CollectForbiddenFolders(string currentDir, string srcRoot, List<string> violations)
    {
        foreach (string subDir in Directory.EnumerateDirectories(currentDir))
        {
            string name = Path.GetFileName(subDir);
            if (IgnoredDirectories.Contains(name))
            {
                continue;
            }

            if (ForbiddenFolderNames.Contains(name))
            {
                violations.Add(Path.GetRelativePath(srcRoot, subDir));
            }

            CollectForbiddenFolders(subDir, srcRoot, violations);
        }
    }
}

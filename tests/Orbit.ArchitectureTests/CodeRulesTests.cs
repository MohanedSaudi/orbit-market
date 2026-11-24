using System.CodeDom.Compiler;
using System.Reflection;
using System.Runtime.CompilerServices;

using ArchUnitNET.Domain;
using ArchUnitNET.Domain.Dependencies;
using ArchUnitNET.Domain.Extensions;

using Assembly = System.Reflection.Assembly;

namespace Orbit.ArchitectureTests;

[Collection(ArchitectureTestSuite.Name)]
public sealed class CodeRulesTests(ArchitectureFixture fixture)
{
    private static readonly string[] ForbiddenClockMembers =
    [
        "System.DateTime::get_UtcNow()",
        "System.DateTime::get_Now()",
        "System.DateTimeOffset::get_UtcNow()",
        "System.DateTimeOffset::get_Now()",
    ];

    private static readonly string[] BannedLibraries =
    [
        "MediatR",
        "MassTransit",
        "AutoMapper",
        "FluentAssertions",
    ];

    private static readonly HashSet<string> ExcludedAsyncMethodNames = new(StringComparer.Ordinal)
    {
        "Main",
        "DisposeAsync",
        "MoveNextAsync",
    };

    [Fact]
    public void ProductionCode_ShouldNotCall_SystemClock()
    {
        List<string> violations = [];

        foreach (MethodMember method in fixture.Architecture.MethodMembers)
        {
            if (method.DeclaringType.HasAttribute(typeof(GeneratedCodeAttribute).FullName))
            {
                continue;
            }

            foreach (MethodCallDependency call in method.Dependencies.OfType<MethodCallDependency>())
            {
                string target = call.TargetMember.FullName;
                if (ForbiddenClockMembers.Any(forbidden => target.Contains(forbidden, StringComparison.Ordinal)))
                {
                    violations.Add($"{method.DeclaringType.FullName}.{method.Name} calls {target}");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Use TimeProvider instead of DateTime/DateTimeOffset clock properties:" + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void Projects_ShouldNotReference_BannedLibraries()
    {
        List<string> violations = [];

        violations.AddRange(fixture.CentralPackageVersions
            .Where(IsBannedLibrary)
            .Select(package => $"Directory.Packages.props pins banned package {package}"));

        foreach (SourceProject project in fixture.SourceProjects)
        {
            violations.AddRange(project.PackageReferences
                .Where(IsBannedLibrary)
                .Select(package => $"{project.Name} references banned package {package}"));
        }

        foreach (Assembly assembly in fixture.ProductionAssemblies)
        {
            violations.AddRange(assembly.GetReferencedAssemblies()
                .Select(reference => reference.Name)
                .Where(name => name is not null && IsBannedLibrary(name))
                .Select(name => $"{assembly.GetName().Name} references banned assembly {name}"));
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void AsyncMethods_ShouldAccept_CancellationToken()
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        List<string> violations = [];

        foreach (Assembly assembly in fixture.ProductionAssemblies)
        {
            foreach (Type type in ArchitectureFixture.GetLoadableTypes(assembly))
            {
                if (IsGeneratedOrExcludedType(type))
                {
                    continue;
                }

                HashSet<MethodInfo> externalInterfaceMethods = GetExternalInterfaceTargetMethods(type);

                foreach (MethodInfo method in type.GetMethods(flags))
                {
                    if (!IsAsyncMethod(method) || IsExcludedAsyncMethod(method, externalInterfaceMethods))
                    {
                        continue;
                    }

                    bool hasCancellationToken = method.GetParameters()
                        .Any(parameter => parameter.ParameterType == typeof(CancellationToken));

                    if (!hasCancellationToken)
                    {
                        violations.Add($"{type.FullName}.{method.Name} must accept a CancellationToken");
                    }
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    private static bool IsBannedLibrary(string packageOrAssemblyName) =>
        BannedLibraries.Any(banned =>
            string.Equals(packageOrAssemblyName, banned, StringComparison.OrdinalIgnoreCase) ||
            packageOrAssemblyName.StartsWith(banned + ".", StringComparison.OrdinalIgnoreCase));

    private static bool IsGeneratedOrExcludedType(Type type) =>
        type.Name.Contains('<', StringComparison.Ordinal) ||
        type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) ||
        type.IsDefined(typeof(GeneratedCodeAttribute), inherit: false);

    private static bool IsAsyncMethod(MethodInfo method)
    {
        if (method.IsDefined(typeof(AsyncStateMachineAttribute), inherit: false))
        {
            return true;
        }

        Type returnType = method.ReturnType;
        if (returnType == typeof(Task) || returnType == typeof(ValueTask))
        {
            return true;
        }

        if (!returnType.IsGenericType)
        {
            return false;
        }

        Type genericDef = returnType.GetGenericTypeDefinition();
        return genericDef == typeof(Task<>) ||
               genericDef == typeof(ValueTask<>) ||
               genericDef == typeof(IAsyncEnumerable<>);
    }

    private static bool IsExcludedAsyncMethod(MethodInfo method, HashSet<MethodInfo> externalInterfaceMethods)
    {
        if (method.IsSpecialName ||
            method.Name.Contains('<', StringComparison.Ordinal) ||
            method.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) ||
            method.IsDefined(typeof(GeneratedCodeAttribute), inherit: false) ||
            ExcludedAsyncMethodNames.Contains(method.Name))
        {
            return true;
        }

        if (typeof(Delegate).IsAssignableFrom(method.DeclaringType) &&
            method.Name is "BeginInvoke" or "EndInvoke")
        {
            return true;
        }

        MethodInfo baseDefinition = method.GetBaseDefinition();
        if (baseDefinition != method && !IsOrbitAssembly(baseDefinition.DeclaringType?.Assembly))
        {
            return true;
        }

        return externalInterfaceMethods.Contains(method);
    }

    private static HashSet<MethodInfo> GetExternalInterfaceTargetMethods(Type type)
    {
        HashSet<MethodInfo> targets = [];
        if (type.IsInterface || type.ContainsGenericParameters)
        {
            return targets;
        }

        foreach (Type iface in type.GetInterfaces())
        {
            if (IsOrbitAssembly(iface.Assembly))
            {
                continue;
            }

            InterfaceMapping map = type.GetInterfaceMap(iface);
            for (int i = 0; i < map.InterfaceMethods.Length; i++)
            {
                bool interfaceHasToken = map.InterfaceMethods[i].GetParameters()
                    .Any(parameter => parameter.ParameterType == typeof(CancellationToken));
                if (!interfaceHasToken)
                {
                    targets.Add(map.TargetMethods[i]);
                }
            }
        }

        return targets;
    }

    private static bool IsOrbitAssembly(Assembly? assembly) =>
        assembly?.GetName().Name?.StartsWith("Orbit.", StringComparison.Ordinal) == true;
}

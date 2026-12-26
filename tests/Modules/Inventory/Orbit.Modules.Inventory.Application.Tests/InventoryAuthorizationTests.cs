using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

using Orbit.Modules.Inventory.Presentation;

namespace Orbit.Modules.Inventory.Application.Tests;

public sealed class InventoryAuthorizationTests
{
    [Fact]
    public async Task AddInventoryAuthorization_RegistersAuthenticatedPolicyRequiringAuthenticatedUser()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddInventoryAuthorization();

        await using ServiceProvider provider = services.BuildServiceProvider();
        IAuthorizationPolicyProvider policyProvider = provider.GetRequiredService<IAuthorizationPolicyProvider>();

        AuthorizationPolicy? policy = await policyProvider.GetPolicyAsync(InventoryPolicies.Authenticated);

        Assert.NotNull(policy);
        Assert.Contains(policy.Requirements, r => r is DenyAnonymousAuthorizationRequirement);
    }
}

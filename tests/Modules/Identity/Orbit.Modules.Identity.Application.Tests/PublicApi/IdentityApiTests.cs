using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Roles.GrantRole;
using Orbit.Modules.Identity.Application.Roles.SuspendUser;
using Orbit.Modules.Identity.Application.Tests.TestDoubles;
using Orbit.Modules.Identity.Contracts;
using Orbit.Modules.Identity.Contracts.Dtos;
using Orbit.Modules.Identity.Domain.Roles;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Tests.PublicApi;

public sealed class IdentityApiTests
{
    [Fact]
    public async Task GetUserProfileAsync_ReturnsProfileDto_AndNullForUnknownOrEmpty()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        UserProfile profile = SeedProfile(host, "kc-sub-api-1", "vendor@nile.eg", verified: true);

        using IServiceScope scope = host.Services.CreateScope();
        IIdentityApi api = scope.ServiceProvider.GetRequiredService<IIdentityApi>();

        UserProfileDto? found = await api.GetUserProfileAsync(profile.Id.Value, ct);
        Assert.NotNull(found);
        Assert.Equal(profile.Id.Value, found.UserId);
        Assert.Equal("vendor@nile.eg", found.Email);
        Assert.True(found.EmailVerified);

        Assert.Null(await api.GetUserProfileAsync(Guid.Empty, ct));
        Assert.Null(await api.GetUserProfileAsync(Guid.CreateVersion7(), ct));
    }

    [Fact]
    public async Task IsEmailVerifiedAsync_ReflectsProfileVerificationState()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        UserProfile unverified = SeedProfile(host, "kc-sub-api-2", "new@nile.eg", verified: false);
        UserProfile verified = SeedProfile(host, "kc-sub-api-3", "verified@nile.eg", verified: true);

        using IServiceScope scope = host.Services.CreateScope();
        IIdentityApi api = scope.ServiceProvider.GetRequiredService<IIdentityApi>();

        Assert.False(await api.IsEmailVerifiedAsync(unverified.Id.Value, ct));
        Assert.True(await api.IsEmailVerifiedAsync(verified.Id.Value, ct));
        Assert.False(await api.IsEmailVerifiedAsync(Guid.CreateVersion7(), ct));
    }

    [Fact]
    public async Task GetUserRolesAsync_AndIsUserSuspendedAsync_ReflectRoleAndSuspensionState()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        UserProfile profile = SeedProfile(host, "kc-sub-api-4", "merchant@nile.eg", verified: true);

        using (IServiceScope scope1 = host.Services.CreateScope())
        {
            Result grant = await scope1.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new GrantRoleCommand(profile.Id.Value, RoleName.VendorOwner.Value), ct);
            Assert.True(grant.IsSuccess);
        }

        using (IServiceScope scope2 = host.Services.CreateScope())
        {
            IIdentityApi api = scope2.ServiceProvider.GetRequiredService<IIdentityApi>();
            IReadOnlyList<string> roles = await api.GetUserRolesAsync(profile.Id.Value, ct);
            Assert.Contains(RoleName.VendorOwner.Value, roles);
            Assert.False(await api.IsUserSuspendedAsync(profile.Id.Value, ct));
        }

        using (IServiceScope scope3 = host.Services.CreateScope())
        {
            Result suspend = await scope3.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new SuspendUserCommand(profile.Id.Value, "Policy violation"), ct);
            Assert.True(suspend.IsSuccess);
        }

        using (IServiceScope scope4 = host.Services.CreateScope())
        {
            IIdentityApi api = scope4.ServiceProvider.GetRequiredService<IIdentityApi>();
            Assert.True(await api.IsUserSuspendedAsync(profile.Id.Value, ct));
        }
    }

    private static UserProfile SeedProfile(
        IdentityEndpointTestHost host,
        string subjectId,
        string emailAddress,
        bool verified)
    {
        Email email = Email.Create(emailAddress).Value;
        UserProfile profile = UserProfile.Register(subjectId, email, "Test User", null, host.TimeProvider).Value;
        if (verified)
        {
            Assert.True(profile.VerifyEmail(host.TimeProvider).IsSuccess);
        }

        profile.ClearDomainEvents();
        host.Profiles.AddAsync(profile, CancellationToken.None).GetAwaiter().GetResult();
        return profile;
    }
}

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Tests.TestDoubles;
using Orbit.Modules.Identity.Application.UserProfiles.AnonymizeUser;
using Orbit.Modules.Identity.Application.UserProfiles.RequestAccountDeletion;
using Orbit.Modules.Identity.Domain.Security;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Tests.UserProfiles;

public sealed class PdplErasureCompletenessTests
{
    [Fact]
    public async Task AnonymizeUser_ScrubsIpDeviceInfoAndUserAgent_AcrossAllSessionsAndSecurityIncidents()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(t0, cancellationToken: ct);

        UserProfile profile = UserProfile.Register(
            "kc-pdpl-1",
            Email.Create("pdpl@orbit.market").Value,
            "Omar Adel",
            PhoneNumber.Create("+201012345678").Value,
            host.TimeProvider).Value;
        profile.ClearDomainEvents();
        await host.Profiles.AddAsync(profile, ct);

        UserSession activeSession = UserSession.Start(
            profile.Id, "sid-act", "h-act", t0.AddHours(12), "Safari iOS", "197.50.1.10", host.TimeProvider).Value;
        UserSession oldRevokedSession = UserSession.Start(
            profile.Id, "sid-old", "h-old", t0.AddHours(12), "Firefox Linux", "197.50.1.99", host.TimeProvider).Value;
        Assert.True(oldRevokedSession.Revoke("UserLogout", host.TimeProvider).IsSuccess);
        await host.Sessions.AddAsync(activeSession, ct);
        await host.Sessions.AddAsync(oldRevokedSession, ct);

        SecurityIncident incident = SecurityIncident.RecordMfaEnrolled(
            profile.Id, "totp", "197.50.1.55", "Mozilla/5.0 Chrome/131", host.TimeProvider).Value;
        await host.SecurityIncidents.AddAsync(incident, ct);

        using (IServiceScope s1 = host.Services.CreateScope())
        {
            Result<RequestAccountDeletionResponse> req = await s1.ServiceProvider
                .GetRequiredService<IDispatcher>()
                .SendAsync(new RequestAccountDeletionCommand("kc-pdpl-1"), ct);
            Assert.True(req.IsSuccess);
        }

        host.TimeProvider.Advance(TimeSpan.FromDays(30));

        using (IServiceScope s2 = host.Services.CreateScope())
        {
            Result res = await s2.ServiceProvider
                .GetRequiredService<IDispatcher>()
                .SendAsync(new AnonymizeUserCommand(profile.Id.Value), ct);
            Assert.True(res.IsSuccess);
        }

        Assert.Null(activeSession.IpAddress);
        Assert.Null(activeSession.DeviceInfo);
        Assert.Null(oldRevokedSession.IpAddress);
        Assert.Null(oldRevokedSession.DeviceInfo);
        Assert.Null(incident.Event.IpAddress);
        Assert.Null(incident.Event.UserAgent);
    }
}

using System.Net;
using System.Net.Http.Json;

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Tests.TestDoubles;
using Orbit.Modules.Identity.Application.UserProfiles.GetMyProfile;
using Orbit.Modules.Identity.Application.UserProfiles.VerifyEmail;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Tests.UserProfiles;

public sealed class VerifyEmailHandlerTests
{
    [Fact]
    public async Task VerifyEmail_UnverifiedProfile_MarksVerified_AndEmitsEmailVerifiedOutboxEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset registeredAt = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(registeredAt, cancellationToken: ct);

        UserProfile profile = SeedUnverifiedProfile(host, "kc-sub-verify-1", "verify@orbit.market");
        host.TimeProvider.Advance(TimeSpan.FromMinutes(7));

        using IServiceScope scope = host.Services.CreateScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Result result = await dispatcher.SendAsync(new VerifyEmailCommand("kc-sub-verify-1"), ct);

        Assert.True(result.IsSuccess);
        Assert.True(profile.EmailVerified);
        Assert.Equal(registeredAt.AddMinutes(7), profile.EmailVerifiedAt);

        CapturedOutboxEvent outboxEvent = Assert.Single(host.Outbox.Events);
        Assert.Equal("identity.email-verified", outboxEvent.EventType);
        Assert.Equal(1, outboxEvent.Version);

        EmailVerifiedIntegrationEvent integrationEvent = Assert.IsType<EmailVerifiedIntegrationEvent>(outboxEvent.Payload);
        Assert.Equal(profile.Id.Value, integrationEvent.UserId);
        Assert.Equal("verify@orbit.market", integrationEvent.Email);
        Assert.Equal(registeredAt.AddMinutes(7), integrationEvent.OccurredAt);
    }

    [Fact]
    public async Task VerifyEmail_CalledTwice_IsIdempotent_AndEmitsEmailVerifiedOnce()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);

        UserProfile profile = SeedUnverifiedProfile(host, "kc-sub-verify-2", "idempotent@orbit.market");

        using (IServiceScope scope1 = host.Services.CreateScope())
        {
            Result first = await scope1.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new VerifyEmailCommand("kc-sub-verify-2"), ct);
            Assert.True(first.IsSuccess);
        }

        DateTimeOffset? firstVerifiedAt = profile.EmailVerifiedAt;
        host.TimeProvider.Advance(TimeSpan.FromMinutes(10));

        using (IServiceScope scope2 = host.Services.CreateScope())
        {
            Result second = await scope2.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new VerifyEmailCommand("kc-sub-verify-2"), ct);
            Assert.True(second.IsSuccess);
        }

        Assert.True(profile.EmailVerified);
        Assert.Equal(firstVerifiedAt, profile.EmailVerifiedAt);
        Assert.Single(host.Outbox.Events);
    }

    [Fact]
    public async Task VerifyEmail_UnknownSubject_ReturnsNotFoundError_AndEmitsNoOutboxEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);

        using IServiceScope scope = host.Services.CreateScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Result result = await dispatcher.SendAsync(new VerifyEmailCommand("kc-missing-subject"), ct);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.NotFound, result.Error.Type);
        Assert.Empty(host.Outbox.Events);
    }

    [Fact]
    public async Task GetMyProfile_AuthenticatedUser_ReturnsProfile_AndUnauthenticatedReturns401()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        UserProfile profile = SeedUnverifiedProfile(host, "kc-sub-me-1", "me@orbit.market");

        using HttpResponseMessage unauthResp = await host.Client.GetAsync("/api/v1/identity/profiles/me", ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);

        using HttpRequestMessage authReq = new(HttpMethod.Get, "/api/v1/identity/profiles/me");
        authReq.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-sub-me-1");
        using HttpResponseMessage authResp = await host.Client.SendAsync(authReq, ct);

        Assert.Equal(HttpStatusCode.OK, authResp.StatusCode);
        GetMyProfileResponse? body = await authResp.Content.ReadFromJsonAsync<GetMyProfileResponse>(ct);
        Assert.NotNull(body);
        Assert.Equal(profile.Id.Value, body.UserId);
        Assert.Equal("kc-sub-me-1", body.KeycloakSubjectId);
        Assert.Equal("me@orbit.market", body.Email);
        Assert.False(body.EmailVerified);

        using HttpRequestMessage missingReq = new(HttpMethod.Get, "/api/v1/identity/profiles/me");
        missingReq.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-sub-unknown");
        using HttpResponseMessage missingResp = await host.Client.SendAsync(missingReq, ct);
        Assert.Equal(HttpStatusCode.NotFound, missingResp.StatusCode);
    }

    private static UserProfile SeedUnverifiedProfile(
        IdentityEndpointTestHost host,
        string keycloakSubjectId,
        string emailAddress)
    {
        Email email = Email.Create(emailAddress).Value;
        UserProfile profile = UserProfile.Register(
            keycloakSubjectId,
            email,
            "Test Buyer",
            phoneNumber: null,
            host.TimeProvider).Value;

        profile.ClearDomainEvents();
        host.Profiles.AddAsync(profile, CancellationToken.None).GetAwaiter().GetResult();
        return profile;
    }
}

using System.Net;
using System.Net.Http.Json;

using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Tests.TestDoubles;
using Orbit.Modules.Identity.Application.UserProfiles.AnonymizeUser;
using Orbit.Modules.Identity.Application.UserProfiles.RequestAccountDeletion;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.Sessions;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Tests.UserProfiles;

public sealed class RequestAccountDeletionAndAnonymizeTests
{
    [Fact]
    public async Task RequestAccountDeletion_Endpoint_RequiresAuthentication_AndTransitionsToPendingDeletionWith30DayGrace()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset requestedAt = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(requestedAt, cancellationToken: ct);
        UserProfile profile = SeedProfileWithSession(host, "kc-sub-del-1", "buyer.del@orbit.market", "Mona Hassan", "+201012345678", "sid-del-1");

        using HttpResponseMessage unauthResp = await host.Client.PostAsync("/api/v1/identity/profiles/me/deletion-request", content: null, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);

        using HttpRequestMessage authReq = new(HttpMethod.Post, "/api/v1/identity/profiles/me/deletion-request");
        authReq.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-sub-del-1");
        using HttpResponseMessage authResp = await host.Client.SendAsync(authReq, ct);

        Assert.Equal(HttpStatusCode.Accepted, authResp.StatusCode);
        RequestAccountDeletionResponse? body = await authResp.Content.ReadFromJsonAsync<RequestAccountDeletionResponse>(ct);
        Assert.NotNull(body);
        Assert.Equal(profile.Id.Value, body.UserId);
        Assert.Equal(nameof(UserProfileStatus.PendingDeletion), body.Status);
        Assert.Equal(requestedAt, body.DeletionRequestedAt);
        Assert.Equal(requestedAt.AddDays(30), body.DeletionGraceEndsAt);

        Assert.Equal(UserProfileStatus.PendingDeletion, profile.Status);
        Assert.Equal(requestedAt, profile.DeletionRequestedAt);
        Assert.Equal(requestedAt.AddDays(30), profile.DeletionGraceEndsAt);

        CapturedOutboxEvent outboxEvent = Assert.Single(host.Outbox.Events);
        Assert.Equal("identity.user-deletion-requested", outboxEvent.EventType);
        Assert.Equal(1, outboxEvent.Version);
        UserDeletionRequestedIntegrationEvent integrationEvent = Assert.IsType<UserDeletionRequestedIntegrationEvent>(outboxEvent.Payload);
        Assert.Equal(profile.Id.Value, integrationEvent.UserId);
        Assert.Equal(requestedAt.AddDays(30), integrationEvent.GraceEndsAt);

        // Duplicate request returns 409 Conflict without duplicate outbox emission.
        using HttpRequestMessage dupReq = new(HttpMethod.Post, "/api/v1/identity/profiles/me/deletion-request");
        dupReq.Headers.Add(TestHeaderAuthHandler.SubjectHeader, "kc-sub-del-1");
        using HttpResponseMessage dupResp = await host.Client.SendAsync(dupReq, ct);

        Assert.Equal(HttpStatusCode.Conflict, dupResp.StatusCode);
        Assert.Single(host.Outbox.Events);
    }

    [Fact]
    public async Task AnonymizeUser_Before30Days_ReturnsConflict_AndPreservesPiiAndSessions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset requestedAt = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(requestedAt, cancellationToken: ct);
        UserProfile profile = SeedProfileWithSession(host, "kc-sub-del-2", "grace@orbit.market", "Tariq Adel", "+201112345678", "sid-grace-1");

        using (IServiceScope scope1 = host.Services.CreateScope())
        {
            Result<RequestAccountDeletionResponse> reqResult = await scope1.ServiceProvider
                .GetRequiredService<IDispatcher>()
                .SendAsync(new RequestAccountDeletionCommand("kc-sub-del-2"), ct);
            Assert.True(reqResult.IsSuccess);
        }

        // Day 29: 23 hours before grace ends.
        host.TimeProvider.Advance(TimeSpan.FromDays(29));

        using (IServiceScope scope2 = host.Services.CreateScope())
        {
            Result earlyResult = await scope2.ServiceProvider
                .GetRequiredService<IDispatcher>()
                .SendAsync(new AnonymizeUserCommand(profile.Id.Value), ct);

            Assert.True(earlyResult.IsFailure);
            Assert.Equal(UserProfileErrors.DeletionGracePeriodNotElapsed.Code, earlyResult.Error.Code);
        }

        Assert.Equal(UserProfileStatus.PendingDeletion, profile.Status);
        Assert.Equal("grace@orbit.market", profile.Email?.Value);
        Assert.Equal("Tariq Adel", profile.DisplayName);
        Assert.Equal("+201112345678", profile.PhoneNumber?.Value);
        Assert.False(await host.SessionRevocationStore.IsSessionRevokedAsync("sid-grace-1", ct));
        Assert.Null(await host.NotBeforeStore.GetNotBeforeAsync("kc-sub-del-2", ct));
        Assert.Single(host.Outbox.Events); // Only UserDeletionRequested
    }

    [Fact]
    public async Task AnonymizeUser_After30Days_ErasesPii_RevokesSessionsSynchronouslyInRedis_AndEmitsUserAnonymizedOutbox()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset requestedAt = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(requestedAt, cancellationToken: ct);
        UserProfile profile = SeedProfileWithSession(host, "kc-sub-del-3", "erase@orbit.market", "Nadia Samir", "+201212345678", "sid-erase-1");

        using (IServiceScope scope1 = host.Services.CreateScope())
        {
            Result<RequestAccountDeletionResponse> reqResult = await scope1.ServiceProvider
                .GetRequiredService<IDispatcher>()
                .SendAsync(new RequestAccountDeletionCommand("kc-sub-del-3"), ct);
            Assert.True(reqResult.IsSuccess);
        }

        host.TimeProvider.Advance(TimeSpan.FromDays(30));
        DateTimeOffset anonymizedAt = host.TimeProvider.GetUtcNow();

        using (IServiceScope scope2 = host.Services.CreateScope())
        {
            Result anonymizeResult = await scope2.ServiceProvider
                .GetRequiredService<IDispatcher>()
                .SendAsync(new AnonymizeUserCommand(profile.Id.Value), ct);
            Assert.True(anonymizeResult.IsSuccess);
        }

        Assert.Equal(UserProfileStatus.Anonymized, profile.Status);
        Assert.Null(profile.Email);
        Assert.Null(profile.PhoneNumber);
        Assert.Null(profile.DisplayName);
        Assert.Equal(anonymizedAt, profile.AnonymizedAt);

        UserSession session = Assert.Single(host.Sessions.Sessions);
        Assert.Equal(SessionStatus.Revoked, session.Status);
        Assert.Equal("AccountAnonymized", session.RevocationReason);

        Assert.True(await host.SessionRevocationStore.IsSessionRevokedAsync("sid-erase-1", ct));
        Assert.Equal(anonymizedAt, await host.NotBeforeStore.GetNotBeforeAsync("kc-sub-del-3", ct));
        Assert.Contains("kc-sub-del-3", host.KeycloakSessionClient.LoggedOutSubjects);
        Assert.Contains("kc-sub-del-3", host.KeycloakRoleSynchronizer.DisabledSubjects);

        Assert.Equal(3, host.Outbox.Events.Count);
        Assert.Contains(host.Outbox.Events, e => e.EventType == "identity.user-deletion-requested");
        Assert.Contains(host.Outbox.Events, e => e.EventType == "identity.session-revoked");

        CapturedOutboxEvent anonEvent = Assert.Single(host.Outbox.Events, e => e.EventType == "identity.user-anonymized");
        Assert.Equal(1, anonEvent.Version);
        UserAnonymizedIntegrationEvent payload = Assert.IsType<UserAnonymizedIntegrationEvent>(anonEvent.Payload);
        Assert.Equal(profile.Id.Value, payload.UserId);
        Assert.Equal(anonymizedAt, payload.OccurredAt);
    }

    [Fact]
    public async Task AnonymizeDueUsers_ClaimsOnlyElapsedPendingDeletionUsers_AndLeavesOthersUntouched()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset t0 = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(t0, cancellationToken: ct);

        UserProfile dueUser = SeedProfileWithSession(host, "kc-due-1", "due@orbit.market", "Due User", "+201000000001", "sid-due-1");
        UserProfile laterUser = SeedProfileWithSession(host, "kc-later-1", "later@orbit.market", "Later User", "+201000000002", "sid-later-1");
        UserProfile activeUser = SeedProfileWithSession(host, "kc-active-1", "active@orbit.market", "Active User", "+201000000003", "sid-active-1");

        using (IServiceScope s1 = host.Services.CreateScope())
        {
            await s1.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new RequestAccountDeletionCommand("kc-due-1"), ct);
        }

        host.TimeProvider.Advance(TimeSpan.FromDays(5));

        using (IServiceScope s2 = host.Services.CreateScope())
        {
            await s2.ServiceProvider.GetRequiredService<IDispatcher>()
                .SendAsync(new RequestAccountDeletionCommand("kc-later-1"), ct);
        }

        // Advance 25 more days -> t0 + 30d: dueUser elapsed, laterUser still has 5d left.
        host.TimeProvider.Advance(TimeSpan.FromDays(25));

        IAnonymizeUsersBatchClaimer fakeClaimer = new InMemoryBatchClaimer(host.Profiles);
        using IServiceScope batchScope = host.Services.CreateScope();
        Abstractions.IIdentityUnitOfWork uow = batchScope.ServiceProvider.GetRequiredService<Abstractions.IIdentityUnitOfWork>();
        await using var tx = await uow.BeginTransactionAsync(ct);

        AnonymizeDueUsersCommandHandler batchHandler = new(
            fakeClaimer,
            host.Profiles,
            host.Sessions,
            host.SecurityIncidents,
            host.KeycloakSessionClient,
            host.KeycloakRoleSynchronizer,
            host.SessionRevocationStore,
            host.NotBeforeStore,
            Microsoft.Extensions.Options.Options.Create(new Orbit.Modules.Identity.Application.Sessions.SessionRevocationOptions()),
            host.TimeProvider,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AnonymizeDueUsersCommandHandler>.Instance);

        Result<AnonymizeDueUsersResult> batchResult = await batchHandler.HandleAsync(new AnonymizeDueUsersCommand(100), ct);
        Assert.True(batchResult.IsSuccess);
        await tx.CommitAsync(ct);

        Assert.Equal(1, batchResult.Value.AnonymizedCount);
        Assert.Equal(UserProfileStatus.Anonymized, dueUser.Status);
        Assert.Null(dueUser.Email);
        Assert.Equal(UserProfileStatus.PendingDeletion, laterUser.Status);
        Assert.Equal("later@orbit.market", laterUser.Email?.Value);
        Assert.Equal(UserProfileStatus.Active, activeUser.Status);
        Assert.Equal("active@orbit.market", activeUser.Email?.Value);
        Assert.Contains(host.Outbox.Events, e => e.EventType == "identity.user-anonymized" && ((UserAnonymizedIntegrationEvent)e.Payload).UserId == dueUser.Id.Value);
    }

    private static UserProfile SeedProfileWithSession(
        IdentityEndpointTestHost host,
        string subjectId,
        string email,
        string displayName,
        string phone,
        string keycloakSessionId)
    {
        UserProfile profile = UserProfile.Register(
            subjectId,
            Email.Create(email).Value,
            displayName,
            PhoneNumber.Create(phone).Value,
            host.TimeProvider).Value;
        profile.ClearDomainEvents();
        host.Profiles.AddAsync(profile, CancellationToken.None).GetAwaiter().GetResult();

        UserSession session = UserSession.Start(
            profile.Id,
            keycloakSessionId,
            "hash-" + keycloakSessionId,
            host.TimeProvider.GetUtcNow().AddHours(12),
            "Chrome Windows",
            "197.50.1.10",
            host.TimeProvider).Value;
        session.ClearDomainEvents();
        host.Sessions.AddAsync(session, CancellationToken.None).GetAwaiter().GetResult();

        return profile;
    }

    private sealed class InMemoryBatchClaimer(InMemoryUserProfileRepository profiles) : IAnonymizeUsersBatchClaimer
    {
        public Task<IReadOnlyList<UserId>> ClaimDueUserIdsAsync(
            DateTimeOffset asOfUtc,
            int batchSize,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<UserId> due =
            [
                .. profiles.Profiles
                    .Where(p => p.Status == UserProfileStatus.PendingDeletion
                                && p.DeletionGraceEndsAt.HasValue
                                && p.DeletionGraceEndsAt.Value <= asOfUtc)
                    .OrderBy(p => p.DeletionGraceEndsAt)
                    .ThenBy(p => p.Id.Value)
                    .Take(batchSize)
                    .Select(p => p.Id),
            ];
            return Task.FromResult(due);
        }
    }
}

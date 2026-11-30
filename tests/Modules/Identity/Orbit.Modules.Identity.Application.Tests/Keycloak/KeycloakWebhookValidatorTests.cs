using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Tests.TestDoubles;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.UserProfiles;
using Orbit.Modules.Identity.Infrastructure;
using Orbit.Modules.Identity.Infrastructure.Keycloak;

namespace Orbit.Modules.Identity.Application.Tests.Keycloak;

public sealed class KeycloakWebhookValidatorTests
{
    [Fact]
    public async Task Webhook_InvalidOrMissingSignature_Returns401_AndPerformsNoSideEffects()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        UserProfile profile = SeedUnverifiedProfile(host, "kc-sub-wh-1", "wh1@orbit.market");

        string payload = BuildKeycloakEventJson(Guid.CreateVersion7(), "VERIFY_EMAIL", "kc-sub-wh-1", "wh1@orbit.market");
        string unixTs = host.TimeProvider.GetUtcNow().ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);

        // 1. Wrong signature
        using HttpRequestMessage badSigReq = new(HttpMethod.Post, "/api/v1/identity/webhooks/keycloak")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        badSigReq.Headers.Add("X-Keycloak-Signature", "sha256=deadbeef");
        badSigReq.Headers.Add("X-Keycloak-Timestamp", unixTs);

        using HttpResponseMessage badSigResp = await host.Client.SendAsync(badSigReq, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, badSigResp.StatusCode);

        // 2. Missing signature
        using HttpRequestMessage missingSigReq = new(HttpMethod.Post, "/api/v1/identity/webhooks/keycloak")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        using HttpResponseMessage missingSigResp = await host.Client.SendAsync(missingSigReq, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, missingSigResp.StatusCode);

        // 3. Stale timestamp (> 5 min skew)
        DateTimeOffset staleTime = host.TimeProvider.GetUtcNow().AddMinutes(-10);
        (string staleSig, string staleTs) = WebhookSigningHelper.Sign(payload, staleTime);
        using HttpRequestMessage staleReq = new(HttpMethod.Post, "/api/v1/identity/webhooks/keycloak")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        staleReq.Headers.Add("X-Keycloak-Signature", staleSig);
        staleReq.Headers.Add("X-Keycloak-Timestamp", staleTs);

        using HttpResponseMessage staleResp = await host.Client.SendAsync(staleReq, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, staleResp.StatusCode);

        Assert.False(profile.EmailVerified);
        Assert.Equal(0, host.Inbox.AcquiredCount);
        Assert.Empty(host.Outbox.Events);
    }

    [Fact]
    public async Task Webhook_SignedVerifyEmailDeliveredTwice_EmitsEmailVerifiedOnceViaInboxDeduplication()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        UserProfile profile = SeedUnverifiedProfile(host, "kc-sub-wh-2", "wh2@orbit.market");

        Guid eventId = Guid.CreateVersion7();
        string payload = BuildKeycloakEventJson(eventId, "VERIFY_EMAIL", "kc-sub-wh-2", "wh2@orbit.market");
        (string signature, string timestamp) = WebhookSigningHelper.Sign(payload, host.TimeProvider.GetUtcNow());

        using HttpResponseMessage firstResp = await SendSignedWebhookAsync(host.Client, payload, signature, timestamp, ct);
        Assert.Equal(HttpStatusCode.OK, firstResp.StatusCode);
        Assert.True(profile.EmailVerified);
        Assert.Equal(1, host.Inbox.AcquiredCount);
        CapturedOutboxEvent outboxEvent = Assert.Single(host.Outbox.Events);
        Assert.Equal("identity.email-verified", outboxEvent.EventType);
        Assert.IsType<EmailVerifiedIntegrationEvent>(outboxEvent.Payload);

        // Second delivery of the exact same signed event -> 200 OK no-op via inbox deduplication.
        using HttpResponseMessage secondResp = await SendSignedWebhookAsync(host.Client, payload, signature, timestamp, ct);
        Assert.Equal(HttpStatusCode.OK, secondResp.StatusCode);
        Assert.Equal(1, host.Inbox.AcquiredCount);
        Assert.Single(host.Outbox.Events);
    }

    [Fact]
    public async Task Webhook_SignedRegisterAfterApiRegistration_IsIdempotentNoOp_PreventingDoubleWriteRace()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);

        // Profile already created by RegisterUserProfileEndpoint
        SeedUnverifiedProfile(host, "kc-sub-race-1", "race@orbit.market");

        string payload = BuildKeycloakEventJson(Guid.CreateVersion7(), "REGISTER", "kc-sub-race-1", "race@orbit.market");
        (string signature, string timestamp) = WebhookSigningHelper.Sign(payload, host.TimeProvider.GetUtcNow());

        using HttpResponseMessage response = await SendSignedWebhookAsync(host.Client, payload, signature, timestamp, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(host.Profiles.Profiles);
        Assert.Empty(host.Outbox.Events);
    }

    [Fact]
    public async Task Webhook_SignedRegisterForNewUser_CreatesProfileAndEmitsUserRegistered()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);

        string payload = BuildKeycloakEventJson(Guid.CreateVersion7(), "REGISTER", "kc-sub-new-1", "kc-new@orbit.market");
        (string signature, string timestamp) = WebhookSigningHelper.Sign(payload, host.TimeProvider.GetUtcNow());

        using HttpResponseMessage response = await SendSignedWebhookAsync(host.Client, payload, signature, timestamp, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        UserProfile created = Assert.Single(host.Profiles.Profiles);
        Assert.Equal("kc-sub-new-1", created.KeycloakSubjectId);
        Assert.Equal("kc-new@orbit.market", created.Email?.Value);
        Assert.False(created.EmailVerified);

        CapturedOutboxEvent outboxEvent = Assert.Single(host.Outbox.Events);
        Assert.Equal("identity.user-registered", outboxEvent.EventType);
        Assert.IsType<UserRegisteredIntegrationEvent>(outboxEvent.Payload);
    }

    [Fact]
    public async Task Webhook_SignedUnhandledEventType_Returns200Ignored()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);

        string payload = BuildKeycloakEventJson(Guid.CreateVersion7(), "LOGIN", "kc-sub-login-1", "login@orbit.market");
        (string signature, string timestamp) = WebhookSigningHelper.Sign(payload, host.TimeProvider.GetUtcNow());

        using HttpResponseMessage response = await SendSignedWebhookAsync(host.Client, payload, signature, timestamp, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(host.Profiles.Profiles);
        Assert.Empty(host.Outbox.Events);
    }

    [Fact]
    public async Task KeycloakAdminClient_CreatesUnverifiedUserAndMaps409ToConflict()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Queue<HttpResponseMessage> responses = new(
        [
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"access_token":"admin-jwt"}""", Encoding.UTF8, "application/json")
            },
            new HttpResponseMessage(HttpStatusCode.Created)
            {
                Headers = { Location = new Uri("http://localhost:8080/admin/realms/orbit/users/kc-uuid-99") }
            },
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"access_token":"admin-jwt"}""", Encoding.UTF8, "application/json")
            },
            new HttpResponseMessage(HttpStatusCode.Conflict)
        ]);

        using StubHttpMessageHandler handler = new(responses);
        using HttpClient httpClient = new(handler);
        IOptions<KeycloakOptions> options = Options.Create(new KeycloakOptions
        {
            BaseUrl = "http://localhost:8080",
            Realm = "orbit",
            AdminClientId = "orbit-admin",
            AdminClientSecret = "secret"
        });

        using KeycloakAdminTokenCache tokenCache = new();
        KeycloakAdminClient client = new(httpClient, options, TimeProvider.System, tokenCache, NullLogger<KeycloakAdminClient>.Instance);

        Result<string> created = await client.CreateUnverifiedUserAsync("new@orbit.market", "Pass!2026", "Omar Ali", ct);
        Assert.True(created.IsSuccess);
        Assert.Equal("kc-uuid-99", created.Value);

        Result<string> conflict = await client.CreateUnverifiedUserAsync("new@orbit.market", "Pass!2026", "Omar Ali", ct);
        Assert.True(conflict.IsFailure);
        Assert.Equal(ErrorType.Conflict, conflict.Error.Type);
    }

    [Fact]
    public void IdentityModule_RegistersStableIntegrationEventContractTypes()
    {
        IntegrationEventTypeRegistry registry = new();
        registry.RegisterIdentityIntegrationEvents();

        Assert.True(registry.TryResolve("identity.user-registered", 1, out Type? registeredType));
        Assert.Equal(typeof(UserRegisteredIntegrationEvent), registeredType);

        Assert.True(registry.TryResolve("identity.email-verified", 1, out Type? verifiedType));
        Assert.Equal(typeof(EmailVerifiedIntegrationEvent), verifiedType);
    }

    private sealed class StubHttpMessageHandler(Queue<HttpResponseMessage> responses) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(responses.Dequeue());
        }
    }

    private static Task<HttpResponseMessage> SendSignedWebhookAsync(
        HttpClient client,
        string payload,
        string signature,
        string timestamp,
        CancellationToken ct)
    {
        HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/identity/webhooks/keycloak")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("X-Keycloak-Signature", signature);
        request.Headers.Add("X-Keycloak-Timestamp", timestamp);
        return client.SendAsync(request, ct);
    }

    private static string BuildKeycloakEventJson(Guid eventId, string type, string userId, string email) =>
        JsonSerializer.Serialize(new
        {
            id = eventId.ToString("D"),
            type,
            time = 1796040000000L,
            userId,
            details = new
            {
                email,
                first_name = "Ali",
                last_name = "Mansour"
            }
        });

    private static UserProfile SeedUnverifiedProfile(
        IdentityEndpointTestHost host,
        string keycloakSubjectId,
        string emailAddress)
    {
        Email email = Email.Create(emailAddress).Value;
        UserProfile profile = UserProfile.Register(
            keycloakSubjectId,
            email,
            "Seeded User",
            phoneNumber: null,
            host.TimeProvider).Value;

        profile.ClearDomainEvents();
        host.Profiles.AddAsync(profile, CancellationToken.None).GetAwaiter().GetResult();
        return profile;
    }
}

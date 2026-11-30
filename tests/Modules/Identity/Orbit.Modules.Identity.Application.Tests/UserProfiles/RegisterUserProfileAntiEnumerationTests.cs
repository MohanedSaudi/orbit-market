using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Identity.Application.Tests.TestDoubles;
using Orbit.Modules.Identity.Application.UserProfiles.RegisterUserProfile;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.UserProfiles;
using Orbit.Modules.Identity.Presentation;
using Orbit.Modules.Identity.Presentation.UserProfiles;

namespace Orbit.Modules.Identity.Application.Tests.UserProfiles;

public sealed class RegisterUserProfileAntiEnumerationTests
{
    [Fact]
    public async Task Register_NewEmail_CreatesUnverifiedProfile_AndEmitsUserRegisteredOutboxEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);

        using HttpResponseMessage response = await host.Client.PostAsJsonAsync(
            "/api/v1/identity/profiles/register",
            new RegisterUserProfileRequest(
                Email: "Buyer@Orbit.Market",
                Password: "StrongPassword!2026",
                DisplayName: "Nadia Hassan",
                PhoneNumber: "01012345678"),
            ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        UserProfile created = Assert.Single(host.Profiles.Profiles);
        Assert.Equal("buyer@orbit.market", created.Email?.Value);
        Assert.Equal("+201012345678", created.PhoneNumber?.Value);
        Assert.Equal("Nadia Hassan", created.DisplayName);
        Assert.False(created.EmailVerified);
        Assert.Null(created.EmailVerifiedAt);
        Assert.Equal(1, host.KeycloakProvisioner.CallCount);

        CapturedOutboxEvent outboxEvent = Assert.Single(host.Outbox.Events);
        Assert.Equal("identity.user-registered", outboxEvent.EventType);
        Assert.Equal(1, outboxEvent.Version);
        UserRegisteredIntegrationEvent integrationEvent = Assert.IsType<UserRegisteredIntegrationEvent>(outboxEvent.Payload);
        Assert.Equal(created.Id.Value, integrationEvent.UserId);
        Assert.Equal(created.KeycloakSubjectId, integrationEvent.KeycloakSubjectId);
        Assert.Equal("buyer@orbit.market", integrationEvent.Email);
    }

    [Fact]
    public async Task Register_DuplicateExistingEmail_ReturnsExactSameStatusAndBody_WithoutCreatingDuplicateOrEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);

        using HttpResponseMessage firstResponse = await host.Client.PostAsJsonAsync(
            "/api/v1/identity/profiles/register",
            new RegisterUserProfileRequest(
                Email: "existing.buyer@orbit.market",
                Password: "StrongPassword!2026",
                DisplayName: "First Attempt",
                PhoneNumber: null),
            ct);
        string firstBody = await firstResponse.Content.ReadAsStringAsync(ct);

        using HttpResponseMessage duplicateResponse = await host.Client.PostAsJsonAsync(
            "/api/v1/identity/profiles/register",
            new RegisterUserProfileRequest(
                Email: "  EXISTING.BUYER@orbit.market  ",
                Password: "AnotherPassword!2026",
                DisplayName: "Second Attempt",
                PhoneNumber: null),
            ct);
        string duplicateBody = await duplicateResponse.Content.ReadAsStringAsync(ct);

        // Strict anti-enumeration: status code, content type, and serialized JSON body must be identical.
        Assert.Equal(HttpStatusCode.Accepted, firstResponse.StatusCode);
        Assert.Equal(firstResponse.StatusCode, duplicateResponse.StatusCode);
        Assert.Equal(
            firstResponse.Content.Headers.ContentType?.MediaType,
            duplicateResponse.Content.Headers.ContentType?.MediaType);
        Assert.Equal(firstBody, duplicateBody);

        // Ensure response never leaks UserId or Keycloak subject.
        using JsonDocument doc = JsonDocument.Parse(firstBody);
        Assert.False(doc.RootElement.TryGetProperty("userId", out _));
        Assert.False(doc.RootElement.TryGetProperty("keycloakSubjectId", out _));

        // Only one profile created, one Keycloak call, and one UserRegistered outbox event.
        Assert.Single(host.Profiles.Profiles);
        Assert.Equal(1, host.KeycloakProvisioner.CallCount);
        Assert.Single(host.Outbox.Events);
    }

    [Fact]
    public async Task Register_WhenKeycloakReportsConflictRace_StillReturnsIdenticalAntiEnumerationResponse()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        host.KeycloakProvisioner.OnCreate = _ => Error.Conflict("Identity.Keycloak.EmailExists", "User already exists in Keycloak.");

        using IServiceScope scope = host.Services.CreateScope();
        IDispatcher dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Result<RegisterUserProfileResponse> result = await dispatcher.SendAsync(
            new RegisterUserProfileCommand(
                Email: "raced@orbit.market",
                Password: "StrongPassword!2026",
                DisplayName: "Raced User",
                PhoneNumber: null),
            ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(RegisterUserProfileResponse.Accepted, result.Value);
        Assert.Empty(host.Profiles.Profiles);
        Assert.Empty(host.Outbox.Events);
    }

    [Fact]
    public async Task Register_InvalidInput_ReturnsProblemDetailsValidationError()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);

        using HttpResponseMessage response = await host.Client.PostAsJsonAsync(
            "/api/v1/identity/profiles/register",
            new RegisterUserProfileRequest(
                Email: "not-an-email",
                Password: "short",
                DisplayName: null,
                PhoneNumber: "12345"),
            ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(host.Profiles.Profiles);
        Assert.Empty(host.Outbox.Events);
    }

    [Fact]
    public async Task RegisterEndpoint_DeclaresAnonymousAndRateLimitPolicies_AndInternalCommandsAreNotExposed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);

        EndpointDataSource endpointDataSource = host.Services.GetRequiredService<EndpointDataSource>();
        RouteEndpoint[] routeEndpoints = [.. endpointDataSource.Endpoints.OfType<RouteEndpoint>()];

        RouteEndpoint registerEndpoint = Assert.Single(
            routeEndpoints,
            e => string.Equals(e.RoutePattern.RawText, "/api/v1/identity/profiles/register", StringComparison.Ordinal));

        Assert.NotNull(registerEndpoint.Metadata.GetMetadata<IAllowAnonymous>());
        EnableRateLimitingAttribute? rateLimit = registerEndpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>();
        Assert.NotNull(rateLimit);
        Assert.Equal(IdentityPolicies.RegistrationRateLimit, rateLimit.PolicyName);

        // AR-04: internal commands such as VerifyEmail must never be mapped as public client endpoints.
        Assert.DoesNotContain(
            routeEndpoints,
            e => e.RoutePattern.RawText?.Contains("verify-email", StringComparison.OrdinalIgnoreCase) == true);
    }
}

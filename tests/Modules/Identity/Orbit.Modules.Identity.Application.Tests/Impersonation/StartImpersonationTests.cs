using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc;

using Orbit.Modules.Identity.Application.Impersonation.StartImpersonation;
using Orbit.Modules.Identity.Application.Tests.TestDoubles;
using Orbit.Modules.Identity.Application.UserProfiles;
using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.Domain.Roles;
using Orbit.Modules.Identity.Domain.Security;
using Orbit.Modules.Identity.Domain.UserProfiles;

namespace Orbit.Modules.Identity.Application.Tests.Impersonation;

public sealed class StartImpersonationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task StartImpersonation_WithoutReason_Returns422AndWritesNoAuditRecord(string? reason)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        (UserProfile agent, UserProfile buyer) = await SeedAgentAndBuyerAsync(host, ct);

        using HttpRequestMessage request = CreateJsonRequest(
            HttpMethod.Post,
            "/api/v1/identity/impersonation/start",
            agent.KeycloakSubjectId,
            "Support",
            new { targetUserId = buyer.Id.Value, reason });

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        ProblemDetails? problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(ct);
        Assert.NotNull(problem);
        Assert.Equal(422, problem.Status);
        Assert.Empty(host.SecurityIncidents.Incidents);
        Assert.Empty(host.Outbox.Events);
    }

    [Fact]
    public async Task StartImpersonation_WithValidReason_ReturnsTimeBoxedSessionAndPersistsImmutableAudit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = new(2026, 12, 16, 13, 0, 0, TimeSpan.Zero);
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(initialTime: now, cancellationToken: ct);
        (UserProfile agent, UserProfile buyer) = await SeedAgentAndBuyerAsync(host, ct);

        using HttpRequestMessage request = CreateJsonRequest(
            HttpMethod.Post,
            "/api/v1/identity/impersonation/start",
            agent.KeycloakSubjectId,
            "Support",
            new { targetUserId = buyer.Id.Value, reason = "Ticket #9821: reproduce EGP checkout address validation error" });

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        StartImpersonationResponse? body = await response.Content.ReadFromJsonAsync<StartImpersonationResponse>(ct);
        Assert.NotNull(body);
        Assert.NotEqual(Guid.Empty, body.ImpersonationId);
        Assert.Equal(agent.Id.Value, body.ActorUserId);
        Assert.Equal(agent.KeycloakSubjectId, body.ActorSubjectId);
        Assert.Equal(buyer.Id.Value, body.SubjectUserId);
        Assert.Equal(buyer.KeycloakSubjectId, body.SubjectKeycloakId);
        Assert.Equal("buyer@orbit.eg", body.SubjectEmail);
        Assert.Equal(now, body.StartedAt);
        Assert.Equal(now.AddMinutes(15), body.ExpiresAt);

        SecurityIncident incident = Assert.Single(host.SecurityIncidents.Incidents);
        Assert.Equal(buyer.Id, incident.UserId);
        Assert.Equal("ImpersonationStarted", incident.Event.EventType);
        Assert.Equal(IncidentSeverity.Medium, incident.Severity);
        Assert.Contains(agent.KeycloakSubjectId, incident.Event.Summary, StringComparison.Ordinal);
        Assert.Contains(buyer.KeycloakSubjectId, incident.Event.Summary, StringComparison.Ordinal);
        Assert.Contains("Ticket #9821", incident.Event.Summary, StringComparison.Ordinal);

        CapturedOutboxEvent outboxEvent = Assert.Single(host.Outbox.Events);
        Assert.Equal(IdentityEventTypes.SecurityIncidentRaised, outboxEvent.EventType);
        SecurityIncidentRaisedIntegrationEvent payload = Assert.IsType<SecurityIncidentRaisedIntegrationEvent>(outboxEvent.Payload);
        Assert.Equal("ImpersonationStarted", payload.EventType);
        Assert.Equal(buyer.Id.Value, payload.UserId);
    }

    [Fact]
    public async Task StartImpersonation_ByNonSupportBuyer_Returns403Forbidden()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        (UserProfile agent, UserProfile buyer) = await SeedAgentAndBuyerAsync(host, ct);

        using HttpRequestMessage request = CreateJsonRequest(
            HttpMethod.Post,
            "/api/v1/identity/impersonation/start",
            agent.KeycloakSubjectId,
            "Buyer",
            new { targetUserId = buyer.Id.Value, reason = "Unauthorized attempt" });

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.SecurityIncidents.Incidents);
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("SupportAgent")]
    [InlineData("VendorOwner")]
    public async Task StartImpersonation_TargetingPrivilegedRole_Returns403Forbidden(string targetRole)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        (UserProfile agent, UserProfile target) = await SeedAgentAndBuyerAsync(host, ct);

        RoleAssignment assignment = RoleAssignment.Create(target.Id, host.TimeProvider);
        Assert.True(assignment.Grant(RoleName.Create(targetRole).Value, host.TimeProvider).IsSuccess);
        assignment.ClearDomainEvents();
        await host.RoleAssignments.AddAsync(assignment, ct);

        using HttpRequestMessage request = CreateJsonRequest(
            HttpMethod.Post,
            "/api/v1/identity/impersonation/start",
            agent.KeycloakSubjectId,
            "Support",
            new { targetUserId = target.Id.Value, reason = "Trying to impersonate privileged user" });

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(host.SecurityIncidents.Incidents);
    }

    [Fact]
    public async Task StartImpersonation_TargetingSelf_Returns409Conflict()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        (UserProfile agent, _) = await SeedAgentAndBuyerAsync(host, ct);

        using HttpRequestMessage request = CreateJsonRequest(
            HttpMethod.Post,
            "/api/v1/identity/impersonation/start",
            agent.KeycloakSubjectId,
            "Support",
            new { targetUserId = agent.Id.Value, reason = "Self impersonation attempt" });

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task StartImpersonation_DurationExceedingMax_Returns422UnprocessableEntity()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        (UserProfile agent, UserProfile buyer) = await SeedAgentAndBuyerAsync(host, ct);

        using HttpRequestMessage request = CreateJsonRequest(
            HttpMethod.Post,
            "/api/v1/identity/impersonation/start",
            agent.KeycloakSubjectId,
            "Support",
            new { targetUserId = buyer.Id.Value, reason = "Ticket #9822", durationMinutes = 120 });

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task StopImpersonation_RecordsImmutableImpersonationEndedAuditEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using IdentityEndpointTestHost host = await IdentityEndpointTestHost.CreateAsync(cancellationToken: ct);
        (UserProfile agent, UserProfile buyer) = await SeedAgentAndBuyerAsync(host, ct);
        Guid impersonationId = Guid.CreateVersion7();

        using HttpRequestMessage request = CreateJsonRequest(
            HttpMethod.Post,
            "/api/v1/identity/impersonation/stop",
            agent.KeycloakSubjectId,
            "Support",
            new { impersonationId, subjectUserId = buyer.Id.Value, endReason = "Issue reproduced" });

        using HttpResponseMessage response = await host.Client.SendAsync(request, ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        SecurityIncident incident = Assert.Single(host.SecurityIncidents.Incidents);
        Assert.Equal(buyer.Id, incident.UserId);
        Assert.Equal("ImpersonationEnded", incident.Event.EventType);
        Assert.Contains(agent.KeycloakSubjectId, incident.Event.Summary, StringComparison.Ordinal);
        Assert.Contains(buyer.KeycloakSubjectId, incident.Event.Summary, StringComparison.Ordinal);
    }

    private static async Task<(UserProfile Agent, UserProfile Buyer)> SeedAgentAndBuyerAsync(
        IdentityEndpointTestHost host,
        CancellationToken ct)
    {
        UserProfile agent = UserProfile.Register(
            "kc-support-01",
            Email.Create("support@orbit.eg").Value,
            "Support Agent",
            null,
            host.TimeProvider).Value;
        agent.ClearDomainEvents();
        await host.Profiles.AddAsync(agent, ct);

        UserProfile buyer = UserProfile.Register(
            "kc-buyer-42",
            Email.Create("buyer@orbit.eg").Value,
            "Cairo Buyer",
            null,
            host.TimeProvider).Value;
        buyer.ClearDomainEvents();
        await host.Profiles.AddAsync(buyer, ct);

        return (agent, buyer);
    }

    private static HttpRequestMessage CreateJsonRequest(
        HttpMethod method,
        string path,
        string subjectId,
        string roles,
        object body)
    {
        HttpRequestMessage request = new(method, path)
        {
            Content = JsonContent.Create(body, options: new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        };
        request.Headers.Add(TestHeaderAuthHandler.SubjectHeader, subjectId);
        request.Headers.Add(TestHeaderAuthHandler.RolesHeader, roles);
        return request;
    }
}

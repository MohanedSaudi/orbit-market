using System.Globalization;
using System.Net;
using System.Text.Json;

using Dapper;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.IntegrationTests.Fixtures;

using StackExchange.Redis;

namespace Orbit.Modules.Identity.IntegrationTests;

[Collection(IdentityTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class RefreshTokenReuseIntegrationTests(IdentityTestFixture fixture)
{
    private const string RefreshTokenReuseEventType = "RefreshTokenReuse";
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);
    [Fact]
    public async Task ReplayingRotatedRefreshToken_RevokesSessionAtKeycloakAndRedis_AndEmitsSecurityIncidentRaisedInDbAndRabbitMq()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        SeededUser user = await fixture.CreateVerifiedUserAsync("reuse-buyer", ct: ct);

        // 1. Sign in via real Orbit.Bff -> real Keycloak 26 PKCE S256 -> encrypted ticket stored in real Redis.
        using HttpClient bffClient = fixture.CreateBffClient(handleCookies: true);
        BffSignInResult signIn = await fixture.SignInViaBffAsync(bffClient, user.Email, user.Password, ct: ct);
        Guid dbSessionId = await fixture.SeedUserSessionAsync(user.ProfileId, signIn.SessionId, signIn.RefreshToken, ct);

        // Confirm BFF proxies cleanly to Orbit.Api before any compromise.
        using (HttpResponseMessage initialResp = await bffClient.GetAsync(new Uri("/api/v1/identity/profiles/me", UriKind.Relative), ct))
        {
            Assert.Equal(HttpStatusCode.OK, initialResp.StatusCode);
        }

        // 2. Rotate RT1 once directly against real Keycloak 26 -> issues RT2 (simulating attacker stealing and rotating RT1).
        (HttpStatusCode rotateStatus, _, KeycloakTokenSet? rotated) =
            await fixture.RefreshTokenAtKeycloakAsync(signIn.RefreshToken, ct);
        Assert.Equal(HttpStatusCode.OK, rotateStatus);
        Assert.NotNull(rotated);
        Assert.NotEqual(signIn.RefreshToken, rotated.RefreshToken);

        // 3. Mark the BFF ticket's access token near expiry so BFF's real refresh flow replays stale RT1 against Keycloak.
        ITicketStore ticketStore = fixture.BffFactory.Services.GetRequiredService<ITicketStore>();
        AuthenticationTicket? ticket = await ticketStore.RetrieveAsync(signIn.SessionKey, ct);
        Assert.NotNull(ticket);
        ticket.Properties.UpdateTokenValue("expires_at", DateTimeOffset.UtcNow.AddSeconds(5).ToString("o", CultureInfo.InvariantCulture));
        await ticketStore.RenewAsync(signIn.SessionKey, ticket, ct);

        // 4. Send a proxied API call through BFF -> BFF attempts refresh with stale RT1 -> Keycloak rejects invalid_grant
        //    and kills the session -> BFF purges Redis session, marks sid revoked, and fires HMAC webhook to Orbit.Api.
        using HttpResponseMessage compromisedResponse = await bffClient.GetAsync(new Uri("/api/v1/identity/profiles/me", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.Unauthorized, compromisedResponse.StatusCode);

        // 5. Verify BFF purged the Redis ticket and wrote orbit:revoked:sid:<sid> synchronously.
        IDatabase redisDb = fixture.Redis.GetDatabase();
        Assert.False(await redisDb.KeyExistsAsync($"orbit:bff:session:{signIn.SessionKey}"));
        Assert.True(await redisDb.KeyExistsAsync($"orbit:revoked:sid:{signIn.SessionId}"));

        // 6. Verify RT2 (the attacker's rotated refresh token) is also dead at real Keycloak 26.
        (HttpStatusCode rt2Status, string rt2Body, _) = await fixture.RefreshTokenAtKeycloakAsync(rotated.RefreshToken, ct);
        Assert.Equal(HttpStatusCode.BadRequest, rt2Status);
        Assert.Contains("invalid_grant", rt2Body, StringComparison.OrdinalIgnoreCase);

        // 7. Verify Orbit.Api persisted SecurityIncident + revoked UserSession in PostgreSQL.
        await using NpgsqlConnection conn = await fixture.OpenDbConnectionAsync(ct);

        (Guid IncidentId, string EventType, string Severity, Guid? SessionId)? incident =
            await conn.QuerySingleOrDefaultAsync<(Guid, string, string, Guid?)>(
                new CommandDefinition(
                    """
                    SELECT id, event_type, severity, session_id
                    FROM identity.security_incidents
                    WHERE user_id = @UserId
                      AND event_type = @EventType
                    ORDER BY occurred_at DESC
                    LIMIT 1;
                    """,
                    new { UserId = user.ProfileId, EventType = RefreshTokenReuseEventType },
                    cancellationToken: ct));

        Assert.NotNull(incident);
        Assert.Equal(RefreshTokenReuseEventType, incident.Value.EventType);
        Assert.Equal("Critical", incident.Value.Severity);
        Assert.Equal(dbSessionId, incident.Value.SessionId);

        string? sessionStatus = await conn.ExecuteScalarAsync<string>(
            new CommandDefinition(
                "SELECT status FROM identity.user_sessions WHERE id = @SessionId;",
                new { SessionId = dbSessionId },
                cancellationToken: ct));
        Assert.Equal("Revoked", sessionStatus);

        // 8. Flush outbox and observe SecurityIncidentRaisedIntegrationEvent on real RabbitMQ.
        await fixture.FlushIdentityOutboxAsync(ct);

        ObservedRabbitMqEvent rabbitEvent = await fixture.WaitForRabbitMqEventAsync(
            ev => ev.EventType == "identity.security-incident-raised" &&
                  ev.AggregateId == incident.Value.IncidentId.ToString("D"),
            TimeSpan.FromSeconds(10),
            ct);

        SecurityIncidentRaisedIntegrationEvent? eventPayload = JsonSerializer.Deserialize<SecurityIncidentRaisedIntegrationEvent>(
            rabbitEvent.PayloadJson,
            WebJsonOptions);
        Assert.NotNull(eventPayload);
        Assert.Equal(incident.Value.IncidentId, eventPayload.IncidentId);
        Assert.Equal(user.ProfileId, eventPayload.UserId);
        Assert.Equal(RefreshTokenReuseEventType, eventPayload.EventType);
        Assert.Equal("Critical", eventPayload.Severity);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Dapper;

using Npgsql;

using Orbit.Modules.Identity.Contracts.IntegrationEvents;
using Orbit.Modules.Identity.IntegrationTests.Fixtures;

namespace Orbit.Modules.Identity.IntegrationTests;

[Collection(IdentityTestSuite.Name)]
[Trait("Category", "Integration")]
public sealed class RegistrationAntiEnumerationIntegrationTests(IdentityTestFixture fixture)
{
    private const string RegisterEndpoint = "/api/v1/identity/profiles/register";
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Register_NewEmail_ProvisionsInKeycloak_PersistsProfile_AndEmitsUserRegisteredToRabbitMq()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient api = fixture.CreateApiClient();
        string email = $"new-buyer-{Guid.NewGuid():N}@orbit.local";

        using HttpResponseMessage response = await api.PostAsJsonAsync(
            RegisterEndpoint,
            new
            {
                email,
                password = "OrbitPassword!2026",
                displayName = "Nadia Hassan",
                phoneNumber = "+201012345678",
            },
            ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        string body = await response.Content.ReadAsStringAsync(ct);
        using JsonDocument doc = JsonDocument.Parse(body);
        Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
        Assert.True(doc.RootElement.TryGetProperty("message", out JsonElement messageEl));
        Assert.False(string.IsNullOrWhiteSpace(messageEl.GetString()));

        // Verify PostgreSQL profile created as unverified.
        await using NpgsqlConnection conn = await fixture.OpenDbConnectionAsync(ct);
        (Guid ProfileId, string KeycloakSubjectId, bool EmailVerified)? profile = await conn.QuerySingleOrDefaultAsync<(Guid, string, bool)>(
            new CommandDefinition(
                """
                SELECT id, keycloak_subject_id, email_verified
                FROM identity.user_profiles
                WHERE email = @Email;
                """,
                new { Email = email },
                cancellationToken: ct));

        Assert.NotNull(profile);
        Assert.NotEqual(Guid.Empty, profile.Value.ProfileId);
        Assert.False(string.IsNullOrWhiteSpace(profile.Value.KeycloakSubjectId));
        Assert.False(profile.Value.EmailVerified);

        // Verify user exists in real Keycloak 26 with VERIFY_EMAIL required action.
        using HttpClient kcAdmin = await fixture.CreateKeycloakAdminClientAsync(ct);
        using HttpResponseMessage kcUserResp = await kcAdmin.GetAsync(
            new Uri($"/admin/realms/{IdentityTestFixture.RealmName}/users/{profile.Value.KeycloakSubjectId}", UriKind.Relative),
            ct);
        Assert.Equal(HttpStatusCode.OK, kcUserResp.StatusCode);
        using JsonDocument kcUserDoc = JsonDocument.Parse(await kcUserResp.Content.ReadAsStringAsync(ct));
        Assert.Equal(email, kcUserDoc.RootElement.GetProperty("email").GetString());
        Assert.False(kcUserDoc.RootElement.GetProperty("emailVerified").GetBoolean());

        // Flush outbox to real RabbitMQ and observe UserRegisteredIntegrationEvent.
        await fixture.FlushIdentityOutboxAsync(ct);

        ObservedRabbitMqEvent rabbitEvent = await fixture.WaitForRabbitMqEventAsync(
            ev => ev.EventType == "identity.user-registered" &&
                  ev.AggregateId == profile.Value.ProfileId.ToString("D"),
            TimeSpan.FromSeconds(10),
            ct);

        Assert.Equal("identity.user-registered", rabbitEvent.RoutingKey);
        UserRegisteredIntegrationEvent? payload = JsonSerializer.Deserialize<UserRegisteredIntegrationEvent>(
            rabbitEvent.PayloadJson,
            WebJsonOptions);
        Assert.NotNull(payload);
        Assert.Equal(profile.Value.ProfileId, payload.UserId);
        Assert.Equal(profile.Value.KeycloakSubjectId, payload.KeycloakSubjectId);
        Assert.Equal(email, payload.Email);
    }

    [Fact]
    public async Task Register_DuplicateExistingEmail_ReturnsIdenticalStatusAndJsonSchema_WithNoSecondEvent()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient api = fixture.CreateApiClient();
        string email = $"dup-buyer-{Guid.NewGuid():N}@orbit.local";

        var payload = new
        {
            email,
            password = "OrbitPassword!2026",
            displayName = "Omar Adel",
            phoneNumber = (string?)null,
        };

        using HttpResponseMessage firstResponse = await api.PostAsJsonAsync(RegisterEndpoint, payload, ct);
        string firstBody = await firstResponse.Content.ReadAsStringAsync(ct);

        using HttpResponseMessage duplicateResponse = await api.PostAsJsonAsync(RegisterEndpoint, payload, ct);
        string duplicateBody = await duplicateResponse.Content.ReadAsStringAsync(ct);

        // Strict anti-enumeration: status code, JSON schema, and JSON content must be identical.
        Assert.Equal(HttpStatusCode.Accepted, firstResponse.StatusCode);
        Assert.Equal(firstResponse.StatusCode, duplicateResponse.StatusCode);
        Assert.Equal(firstResponse.Content.Headers.ContentType?.MediaType, duplicateResponse.Content.Headers.ContentType?.MediaType);
        Assert.Equal(firstBody, duplicateBody);

        using JsonDocument firstDoc = JsonDocument.Parse(firstBody);
        using JsonDocument dupDoc = JsonDocument.Parse(duplicateBody);
        string[] firstKeys = [.. firstDoc.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];
        string[] dupKeys = [.. dupDoc.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];
        Assert.Equal(firstKeys, dupKeys);

        // Verify exactly 1 profile row and 1 UserRegistered outbox row were created.
        await using NpgsqlConnection conn = await fixture.OpenDbConnectionAsync(ct);
        int profileCount = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT COUNT(*) FROM identity.user_profiles WHERE email = @Email;",
                new { Email = email },
                cancellationToken: ct));
        Assert.Equal(1, profileCount);

        Guid profileId = await conn.ExecuteScalarAsync<Guid>(
            new CommandDefinition(
                "SELECT id FROM identity.user_profiles WHERE email = @Email;",
                new { Email = email },
                cancellationToken: ct));

        int outboxCount = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                """
                SELECT COUNT(*)
                FROM identity.outbox_messages
                WHERE type = 'identity.user-registered'
                  AND aggregate_id = @AggregateId;
                """,
                new { AggregateId = profileId.ToString("D") },
                cancellationToken: ct));
        Assert.Equal(1, outboxCount);
    }

    [Fact]
    public async Task Register_EmailExistingOnlyInKeycloak_ReturnsIdenticalResponseWithoutEnumeration()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient api = fixture.CreateApiClient();
        string freshEmail = $"fresh-compare-{Guid.NewGuid():N}@orbit.local";
        string keycloakOnlyEmail = $"kc-only-{Guid.NewGuid():N}@orbit.local";

        // Pre-create user directly in Keycloak only (simulating race or direct Keycloak registration).
        _ = await fixture.CreateKeycloakUserAsync(keycloakOnlyEmail, "OrbitPassword!2026", emailVerified: true, ct: ct);

        using HttpResponseMessage freshResp = await api.PostAsJsonAsync(
            RegisterEndpoint,
            new { email = freshEmail, password = "OrbitPassword!2026", displayName = "Fresh", phoneNumber = (string?)null },
            ct);
        string freshBody = await freshResp.Content.ReadAsStringAsync(ct);

        using HttpResponseMessage conflictResp = await api.PostAsJsonAsync(
            RegisterEndpoint,
            new { email = keycloakOnlyEmail, password = "OrbitPassword!2026", displayName = "Duplicate", phoneNumber = (string?)null },
            ct);
        string conflictBody = await conflictResp.Content.ReadAsStringAsync(ct);

        Assert.Equal(HttpStatusCode.Accepted, freshResp.StatusCode);
        Assert.Equal(freshResp.StatusCode, conflictResp.StatusCode);
        Assert.Equal(freshBody, conflictBody);
    }
}

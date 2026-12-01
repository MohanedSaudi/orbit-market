using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Dapper;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Infrastructure;
using Orbit.Modules.Vendors.IntegrationTests.Fixtures;

namespace Orbit.Modules.Vendors.IntegrationTests;

[Collection(VendorsIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class VendorOnboardingToIdentityRoleIntegrationTests(VendorsIntegrationFixture fixture)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task SubmitAndApproveVendorApplication_PublishesVendorApproved_AndIdentityGrantsVendorOwnerIdempotently()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        (Guid applicantUserId, string subjectId, _) = await fixture.SeedIdentityUserAsync("vendor-owner", ct);
        (Guid adminUserId, _, _) = await fixture.SeedIdentityUserAsync("orbit-admin", ct);

        using HttpClient applicantClient = fixture.CreateClient(applicantUserId, "Buyer");
        using HttpClient adminClient = fixture.CreateClient(adminUserId, "Admin");

        var submitRequest = new
        {
            businessName = "Nile Tech Electronics",
            businessNameAr = "إلكترونيات النيل",
            documents = new[]
            {
                new { documentType = "CommercialRegistration", fileName = "cr.pdf", storageKey = "docs/cr.pdf", contentType = "application/pdf" },
                new { documentType = "TaxCard", fileName = "tax.pdf", storageKey = "docs/tax.pdf", contentType = "application/pdf" },
                new { documentType = "NationalId", fileName = "nid.jpg", storageKey = "docs/nid.jpg", contentType = "image/jpeg" },
                new { documentType = "BankAccountProof", fileName = "bank.pdf", storageKey = "docs/bank.pdf", contentType = "application/pdf" }
            }
        };

        using HttpResponseMessage submitResponse = await applicantClient.PostAsJsonAsync(
            "/api/v1/vendors/applications",
            submitRequest,
            ct);
        Assert.Equal(HttpStatusCode.Created, submitResponse.StatusCode);

        SubmitResponsePayload? submitted = await submitResponse.Content.ReadFromJsonAsync<SubmitResponsePayload>(WebJsonOptions, ct);
        Assert.NotNull(submitted);
        Assert.NotEqual(Guid.Empty, submitted.ApplicationId);

        using HttpResponseMessage approveResponse = await adminClient.PostAsync(
            $"/api/v1/vendors/applications/{submitted.ApplicationId:D}/approve",
            content: null,
            ct);
        Assert.Equal(HttpStatusCode.OK, approveResponse.StatusCode);

        ApproveResponsePayload? approved = await approveResponse.Content.ReadFromJsonAsync<ApproveResponsePayload>(WebJsonOptions, ct);
        Assert.NotNull(approved);
        Assert.NotEqual(Guid.Empty, approved.StoreId);

        await using NpgsqlConnection conn = await fixture.OpenDbConnectionAsync(ct);

        string storeStatus = await conn.QuerySingleAsync<string>(
            new CommandDefinition(
                """SELECT status FROM "vendors".stores WHERE id = @StoreId;""",
                new { approved.StoreId },
                cancellationToken: ct));
        Assert.Equal("Active", storeStatus);

        int flushedCount = await fixture.FlushVendorsOutboxAsync(ct);
        Assert.True(flushedCount >= 2, $"Expected VendorApplicationSubmitted + VendorApproved outbox events, got {flushedCount}.");

        ObservedVendorsEvent observedApproved = await fixture.WaitForObservedEventAsync(
            e => e.EventType == VendorEventTypes.VendorApproved &&
                 string.Equals(e.AggregateId, approved.StoreId.ToString("D"), StringComparison.Ordinal),
            TimeSpan.FromSeconds(10),
            ct);

        bool identityProcessed = await VendorsIntegrationFixture.PollUntilAsync(
            async () =>
            {
                await using NpgsqlConnection pollConn = await fixture.OpenDbConnectionAsync(ct);
                return await pollConn.ExecuteScalarAsync<bool>(
                    new CommandDefinition(
                        """SELECT EXISTS (SELECT 1 FROM "identity".inbox_messages WHERE event_id = @EventId AND processed_at IS NOT NULL);""",
                        new { observedApproved.EventId },
                        cancellationToken: ct));
            },
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(50),
            ct);

        Assert.True(identityProcessed, "Identity consumer did not record VendorApproved in identity.inbox_messages in time.");

        string[] roles = await conn.QuerySingleAsync<string[]>(
            new CommandDefinition(
                """SELECT roles FROM "identity".role_assignments WHERE user_id = @UserId;""",
                new { UserId = applicantUserId },
                cancellationToken: ct));
        Assert.Contains("VendorOwner", roles);

        int grantsForSubject = fixture.KeycloakRoleGrants.Count(g =>
            string.Equals(g.SubjectId, subjectId, StringComparison.Ordinal) &&
            string.Equals(g.RoleName, "VendorOwner", StringComparison.Ordinal));
        Assert.Equal(1, grantsForSubject);

        // Re-deliver the exact same VendorApproved envelope to prove inbox deduplication prevents duplicate grants.
        VendorApprovedIntegrationEvent? approvedPayload = JsonSerializer.Deserialize<VendorApprovedIntegrationEvent>(
            observedApproved.PayloadJson,
            WebJsonOptions);
        Assert.NotNull(approvedPayload);

        IntegrationEventEnvelope duplicateEnvelope = IntegrationEventEnvelope.Create(
            eventId: observedApproved.EventId,
            type: VendorEventTypes.VendorApproved,
            version: 1,
            occurredAt: approvedPayload.OccurredAt,
            correlationId: "dup-corr",
            causationId: "dup-cause",
            traceParent: null,
            aggregateId: observedApproved.AggregateId,
            aggregateVersion: 1L,
            payload: observedApproved.PayloadJson);

        await fixture.PublishRawEnvelopeToVendorsAsync(duplicateEnvelope, ct);
        await fixture.WaitForQueueDrainedAsync(
            Orbit.Modules.Identity.Infrastructure.Messaging.IdentityConsumers.VendorsQueueName,
            TimeSpan.FromSeconds(10),
            ct);

        int grantsAfterDuplicate = fixture.KeycloakRoleGrants.Count(g =>
            string.Equals(g.SubjectId, subjectId, StringComparison.Ordinal) &&
            string.Equals(g.RoleName, "VendorOwner", StringComparison.Ordinal));
        Assert.Equal(1, grantsAfterDuplicate);
    }

    [Fact]
    public async Task VendorsDatabaseRole_CannotQueryIdentitySchema_AndCanAccessVendorsSchema()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string vendorsRole = "orbit_vendors_role_test";
        const string vendorsPass = "vendors_role_pass_2026";
        const string identityRole = "orbit_identity_role_test";
        const string identityPass = "identity_role_pass_2026";

        await using NpgsqlConnection adminConn = await fixture.OpenDbConnectionAsync(ct);

        await ModuleRoleProvisioner.ProvisionAsync(
            adminConn,
            new ModuleDatabaseProvisioningSpec(VendorsModule.SchemaName, vendorsRole, vendorsPass, GrantCreateOnSchema: false),
            ct);

        await ModuleRoleProvisioner.ProvisionAsync(
            adminConn,
            new ModuleDatabaseProvisioningSpec("identity", identityRole, identityPass, GrantCreateOnSchema: false),
            ct);

        string vendorsConnString = fixture.BuildRoleConnectionString(vendorsRole, vendorsPass);
        await using NpgsqlDataSource vendorsDataSource = NpgsqlDataSource.Create(vendorsConnString);
        await using NpgsqlConnectionFactory vendorsFactory = new(vendorsDataSource);
        await using var readConn = await vendorsFactory.OpenReadConnectionAsync(ct);

        int vendorsCount = await readConn.QuerySingleAsync<int>(
            new CommandDefinition(
                """SELECT COUNT(*) FROM "vendors".stores;""",
                cancellationToken: ct));
        Assert.True(vendorsCount >= 0);

        PostgresException ex = await Assert.ThrowsAsync<PostgresException>(() =>
            readConn.QuerySingleAsync<int>(
                new CommandDefinition(
                    """SELECT COUNT(*) FROM "identity".user_profiles;""",
                    cancellationToken: ct)));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, ex.SqlState);
    }

    private sealed record SubmitResponsePayload(Guid ApplicationId);

    private sealed record ApproveResponsePayload(Guid StoreId);
}

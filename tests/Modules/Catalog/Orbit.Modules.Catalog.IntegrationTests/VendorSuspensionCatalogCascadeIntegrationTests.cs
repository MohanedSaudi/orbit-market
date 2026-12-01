using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Dapper;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Catalog.Infrastructure;
using Orbit.Modules.Catalog.Infrastructure.Messaging;
using Orbit.Modules.Catalog.IntegrationTests.Fixtures;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;
using Orbit.Modules.Vendors.Infrastructure;

namespace Orbit.Modules.Catalog.IntegrationTests;

[Collection(CatalogIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class VendorSuspensionCatalogCascadeIntegrationTests(CatalogIntegrationFixture fixture)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task SuspendStore_DeliversVendorSuspendedToCatalogInbox_UnpublishesStoreListingsAndEmitsProductUnpublished()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        Guid ownerUserId = Guid.CreateVersion7();
        Guid otherOwnerUserId = Guid.CreateVersion7();
        Guid adminUserId = Guid.CreateVersion7();
        Guid moderatorUserId = Guid.CreateVersion7();

        Guid suspendedStoreId = await fixture.CreateApprovedStoreAsync(ownerUserId, adminUserId, "Suspended Store", ct);
        Guid unaffectedStoreId = await fixture.CreateApprovedStoreAsync(otherOwnerUserId, adminUserId, "Healthy Store", ct);
        CategoryDto category = await fixture.CreateCategoryAsync(adminUserId, $"appliances-{Guid.NewGuid():N}", ct);

        ProductSummaryDto product1 = await fixture.CreateSubmitAndApproveProductAsync(
            suspendedStoreId,
            ownerUserId,
            moderatorUserId,
            category.Id,
            $"prod-a-{Guid.NewGuid():N}",
            $"SKU-A-{Guid.NewGuid():N}"[..16],
            ct);

        ProductSummaryDto product2 = await fixture.CreateSubmitAndApproveProductAsync(
            suspendedStoreId,
            ownerUserId,
            moderatorUserId,
            category.Id,
            $"prod-b-{Guid.NewGuid():N}",
            $"SKU-B-{Guid.NewGuid():N}"[..16],
            ct);

        ProductSummaryDto unaffectedProduct = await fixture.CreateSubmitAndApproveProductAsync(
            unaffectedStoreId,
            otherOwnerUserId,
            moderatorUserId,
            category.Id,
            $"prod-c-{Guid.NewGuid():N}",
            $"SKU-C-{Guid.NewGuid():N}"[..16],
            ct);

        // Flush prior VendorApproved + ProductPublished events and wait for Catalog inbox to settle before suspension.
        await fixture.FlushVendorsOutboxAsync(ct);
        await fixture.FlushCatalogOutboxAsync(ct);
        await fixture.WaitForQueueDrainedAsync(CatalogConsumers.VendorsQueueName, TimeSpan.FromSeconds(10), ct);

        // Suspend the target store via Vendors Presentation endpoint.
        using HttpClient adminClient = fixture.CreateClient(adminUserId, "Admin");
        using HttpResponseMessage suspendResp = await adminClient.PostAsJsonAsync(
            $"/api/v1/vendors/stores/{suspendedStoreId:D}/suspend",
            new { reason = "Policy compliance review" },
            ct);
        Assert.Equal(HttpStatusCode.NoContent, suspendResp.StatusCode);

        await using NpgsqlConnection conn = await fixture.OpenDbConnectionAsync(ct);
        Guid vendorSuspendedEventId = await conn.QuerySingleAsync<Guid>(
            new CommandDefinition(
                """
                SELECT event_id
                FROM "vendors".outbox_messages
                WHERE type = @Type AND aggregate_id = @AggregateId
                ORDER BY occurred_at DESC
                LIMIT 1;
                """,
                new { Type = VendorEventTypes.VendorSuspended, AggregateId = suspendedStoreId.ToString("D") },
                cancellationToken: ct));

        await fixture.FlushVendorsOutboxAsync(ct);

        bool inboxProcessed = await CatalogIntegrationFixture.PollUntilAsync(
            async () =>
            {
                await using NpgsqlConnection pollConn = await fixture.OpenDbConnectionAsync(ct);
                return await pollConn.ExecuteScalarAsync<bool>(
                    new CommandDefinition(
                        """SELECT EXISTS (SELECT 1 FROM "catalog".inbox_messages WHERE event_id = @EventId AND processed_at IS NOT NULL);""",
                        new { EventId = vendorSuspendedEventId },
                        cancellationToken: ct));
            },
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(50),
            ct);

        Assert.True(inboxProcessed, "Catalog consumer did not process VendorSuspended into catalog.inbox_messages in time.");

        bool storeSummaryActive = await conn.QuerySingleAsync<bool>(
            new CommandDefinition(
                """SELECT is_active FROM "catalog".store_summaries WHERE id = @StoreId;""",
                new { StoreId = suspendedStoreId },
                cancellationToken: ct));
        Assert.False(storeSummaryActive);

        string status1 = await conn.QuerySingleAsync<string>(
            new CommandDefinition("""SELECT status FROM "catalog".products WHERE id = @Id;""", new { Id = product1.ProductId }, cancellationToken: ct));
        string status2 = await conn.QuerySingleAsync<string>(
            new CommandDefinition("""SELECT status FROM "catalog".products WHERE id = @Id;""", new { Id = product2.ProductId }, cancellationToken: ct));
        string statusUnaffected = await conn.QuerySingleAsync<string>(
            new CommandDefinition("""SELECT status FROM "catalog".products WHERE id = @Id;""", new { Id = unaffectedProduct.ProductId }, cancellationToken: ct));

        Assert.Equal("Unpublished", status1);
        Assert.Equal("Unpublished", status2);
        Assert.Equal("Published", statusUnaffected);

        int catalogOutboxFlushed = await fixture.FlushCatalogOutboxAsync(ct);
        Assert.Equal(2, catalogOutboxFlushed);

        ObservedCatalogEvent unpub1 = await fixture.WaitForObservedEventAsync(
            e => e.EventType == CatalogEventTypes.ProductUnpublished &&
                 string.Equals(e.AggregateId, product1.ProductId.ToString("D"), StringComparison.Ordinal),
            TimeSpan.FromSeconds(10),
            ct);
        ObservedCatalogEvent unpub2 = await fixture.WaitForObservedEventAsync(
            e => e.EventType == CatalogEventTypes.ProductUnpublished &&
                 string.Equals(e.AggregateId, product2.ProductId.ToString("D"), StringComparison.Ordinal),
            TimeSpan.FromSeconds(10),
            ct);

        ProductUnpublishedIntegrationEvent? unpubPayload1 = JsonSerializer.Deserialize<ProductUnpublishedIntegrationEvent>(
            unpub1.PayloadJson,
            WebJsonOptions);
        ProductUnpublishedIntegrationEvent? unpubPayload2 = JsonSerializer.Deserialize<ProductUnpublishedIntegrationEvent>(
            unpub2.PayloadJson,
            WebJsonOptions);
        Assert.NotNull(unpubPayload1);
        Assert.NotNull(unpubPayload2);
        Assert.Contains("Policy compliance review", unpubPayload1.Reason, StringComparison.Ordinal);
        Assert.Contains("Policy compliance review", unpubPayload2.Reason, StringComparison.Ordinal);

        // Re-deliver duplicate VendorSuspended event and verify inbox deduplication creates zero extra outbox rows.
        VendorSuspendedIntegrationEvent dupPayload = new(
            vendorSuspendedEventId,
            DateTimeOffset.UtcNow,
            suspendedStoreId,
            "Policy compliance review");
        IntegrationEventEnvelope dupEnvelope = IntegrationEventEnvelope.Create(
            eventId: vendorSuspendedEventId,
            type: VendorEventTypes.VendorSuspended,
            version: 1,
            occurredAt: dupPayload.OccurredAt,
            correlationId: "dup-corr",
            causationId: "dup-cause",
            traceParent: null,
            aggregateId: suspendedStoreId.ToString("D"),
            aggregateVersion: dupPayload.OccurredAt.ToUnixTimeMilliseconds(),
            payload: JsonSerializer.Serialize(dupPayload, WebJsonOptions));

        await fixture.PublishRawEnvelopeToVendorsAsync(dupEnvelope, ct);
        await fixture.WaitForQueueDrainedAsync(CatalogConsumers.VendorsQueueName, TimeSpan.FromSeconds(10), ct);

        int unpubOutboxCount = await conn.QuerySingleAsync<int>(
            new CommandDefinition(
                """
                SELECT COUNT(*)
                FROM "catalog".outbox_messages
                WHERE type = @Type AND aggregate_id IN (@Id1, @Id2);
                """,
                new
                {
                    Type = CatalogEventTypes.ProductUnpublished,
                    Id1 = product1.ProductId.ToString("D"),
                    Id2 = product2.ProductId.ToString("D")
                },
                cancellationToken: ct));
        Assert.Equal(2, unpubOutboxCount);
    }

    [Fact]
    public async Task CatalogDatabaseRole_CannotQueryVendorsSchema_AndCanAccessCatalogSchema()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        const string catalogRole = "orbit_catalog_role_test";
        const string catalogPass = "catalog_role_pass_2026";
        const string vendorsRole = "orbit_vendors_role_cat_test";
        const string vendorsPass = "vendors_role_pass_2026";

        await using NpgsqlConnection adminConn = await fixture.OpenDbConnectionAsync(ct);

        await ModuleRoleProvisioner.ProvisionAsync(
            adminConn,
            new ModuleDatabaseProvisioningSpec(CatalogModule.SchemaName, catalogRole, catalogPass, GrantCreateOnSchema: false),
            ct);

        await ModuleRoleProvisioner.ProvisionAsync(
            adminConn,
            new ModuleDatabaseProvisioningSpec(VendorsModule.SchemaName, vendorsRole, vendorsPass, GrantCreateOnSchema: false),
            ct);

        string catalogConnString = fixture.BuildRoleConnectionString(catalogRole, catalogPass);
        await using NpgsqlDataSource catalogDataSource = NpgsqlDataSource.Create(catalogConnString);
        await using NpgsqlConnectionFactory catalogFactory = new(catalogDataSource);
        await using var readConn = await catalogFactory.OpenReadConnectionAsync(ct);

        int catalogCount = await readConn.QuerySingleAsync<int>(
            new CommandDefinition(
                """SELECT COUNT(*) FROM "catalog".products;""",
                cancellationToken: ct));
        Assert.True(catalogCount >= 0);

        PostgresException ex = await Assert.ThrowsAsync<PostgresException>(() =>
            readConn.QuerySingleAsync<int>(
                new CommandDefinition(
                    """SELECT COUNT(*) FROM "vendors".stores;""",
                    cancellationToken: ct)));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, ex.SqlState);
    }
}

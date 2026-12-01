using System.Text.Json;

using Dapper;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Catalog.IntegrationTests.Fixtures;

namespace Orbit.Modules.Catalog.IntegrationTests;

[Collection(CatalogIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class ProductPublishOutboxIntegrationTests(CatalogIntegrationFixture fixture)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task CreateSubmitAndApproveBilingualProduct_EmitsProductPublishedContractEnvelopeOnRabbitMq()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        Guid ownerUserId = Guid.CreateVersion7();
        Guid adminUserId = Guid.CreateVersion7();
        Guid moderatorUserId = Guid.CreateVersion7();

        Guid storeId = await fixture.CreateApprovedStoreAsync(ownerUserId, adminUserId, "Cairo Electronics", ct);
        CategoryDto category = await fixture.CreateCategoryAsync(adminUserId, $"electronics-{Guid.NewGuid():N}", ct);

        string slug = $"orbit-phone-{Guid.NewGuid():N}";
        string sku = $"ORB-{Guid.NewGuid():N}"[..16];

        ProductSummaryDto published = await fixture.CreateSubmitAndApproveProductAsync(
            storeId,
            ownerUserId,
            moderatorUserId,
            category.Id,
            slug,
            sku,
            ct);

        await using NpgsqlConnection conn = await fixture.OpenDbConnectionAsync(ct);

        string dbStatus = await conn.QuerySingleAsync<string>(
            new CommandDefinition(
                """SELECT status FROM "catalog".products WHERE id = @ProductId;""",
                new { published.ProductId },
                cancellationToken: ct));
        Assert.Equal("Published", dbStatus);

        int flushedCount = await fixture.FlushCatalogOutboxAsync(ct);
        Assert.True(flushedCount >= 2, $"Expected ProductSubmitted + ProductPublished outbox events, got {flushedCount}.");

        ObservedCatalogEvent observed = await fixture.WaitForObservedEventAsync(
            e => e.EventType == CatalogEventTypes.ProductPublished &&
                 string.Equals(e.AggregateId, published.ProductId.ToString("D"), StringComparison.Ordinal),
            TimeSpan.FromSeconds(10),
            ct);

        Assert.Equal(CatalogEventTypes.ProductPublished, observed.RoutingKey);
        Assert.Equal(1, observed.Version);
        Assert.NotEqual(Guid.Empty, observed.EventId);
        Assert.NotEqual(default, observed.OccurredAt);
        Assert.True(observed.AggregateVersion > 0);

        IntegrationEventEnvelope? envelope = JsonSerializer.Deserialize<IntegrationEventEnvelope>(
            observed.RawEnvelopeJson,
            WebJsonOptions);
        Assert.NotNull(envelope);
        Assert.Equal(observed.EventId, envelope.EventId);
        Assert.Equal(CatalogEventTypes.ProductPublished, envelope.Type);
        Assert.Equal(1, envelope.Version);
        Assert.Equal(published.ProductId.ToString("D"), envelope.AggregateId);

        ProductPublishedIntegrationEvent? payload = JsonSerializer.Deserialize<ProductPublishedIntegrationEvent>(
            envelope.Payload,
            WebJsonOptions);
        Assert.NotNull(payload);
        Assert.Equal(published.ProductId, payload.ProductId);
        Assert.Equal(storeId, payload.StoreId);
        Assert.Equal(category.Id, payload.CategoryId);
        Assert.Equal("هاتف ذكي أوربت", payload.TitleAr);
        Assert.Equal("Orbit Smartphone", payload.TitleEn);
        Assert.Single(payload.Variants);
        Assert.Equal(sku, payload.Variants[0].Sku);
        Assert.Equal("أسود 128 جيجا", payload.Variants[0].TitleAr);
        Assert.Equal("Black 128GB", payload.Variants[0].TitleEn);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Dapper;

using Microsoft.AspNetCore.Mvc;

using Npgsql;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Application.Categories.GetCategoryTree;
using Orbit.Modules.Catalog.Application.Products.GetListingDetails;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Infrastructure.Messaging;
using Orbit.Modules.Catalog.IntegrationTests.Fixtures;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;

namespace Orbit.Modules.Catalog.IntegrationTests;

[Collection(CatalogIntegrationSuite.Name)]
[Trait("Category", "Integration")]
public sealed class ListingDetailsAndReadCopyConsumersIntegrationTests(CatalogIntegrationFixture fixture)
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task GetListingDetails_Returns200WithCachedDetails_404ProblemDetailsForDraftOrMissing_AndUpdatesViaRabbitMqReadCopyConsumers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        Guid ownerUserId = Guid.CreateVersion7();
        Guid adminUserId = Guid.CreateVersion7();
        Guid moderatorUserId = Guid.CreateVersion7();

        Guid storeId = await fixture.CreateApprovedStoreAsync(ownerUserId, adminUserId, "Cairo Tech Hub", ct);
        await fixture.FlushVendorsOutboxAsync(ct);

        CategoryDto category = await fixture.CreateCategoryAsync(
            adminUserId,
            $"tech-hub-{Guid.NewGuid():N}",
            ct);

        ProductSummaryDto published = await fixture.CreateSubmitAndApproveProductAsync(
            storeId,
            ownerUserId,
            moderatorUserId,
            category.Id,
            $"orbit-phone-{Guid.NewGuid():N}",
            $"SKU-LD-{Guid.NewGuid():N}"[..16],
            ct);

        ProductSummaryDto draft = await fixture.CreateDraftCustomProductAsync(
            storeId,
            ownerUserId,
            category.Id,
            "مسودة غير منشورة",
            "Draft Unpublished",
            "وصف",
            "Desc",
            "Orbit",
            $"draft-ld-{Guid.NewGuid():N}",
            $"SKU-DR-{Guid.NewGuid():N}"[..16],
            ct);

        Guid skuId = published.Variants[0].VariantId;
        using HttpClient publicClient = fixture.CreateAnonymousClient();

        // 1. Draft and missing listings return 404 RFC 9457 ProblemDetails.
        using HttpResponseMessage draftResp = await publicClient.GetAsync($"/api/v1/catalog/listings/{draft.ProductId:D}", ct);
        Assert.Equal(HttpStatusCode.NotFound, draftResp.StatusCode);
        ProblemDetails? draftProblem = await draftResp.Content.ReadFromJsonAsync<ProblemDetails>(WebJsonOptions, ct);
        Assert.NotNull(draftProblem);
        Assert.Equal(404, draftProblem.Status);

        using HttpResponseMessage missingResp = await publicClient.GetAsync($"/api/v1/catalog/listings/{Guid.CreateVersion7():D}", ct);
        Assert.Equal(HttpStatusCode.NotFound, missingResp.StatusCode);

        // 2. Initial GET /api/v1/catalog/listings/{listingId} warms Redis cache.
        using HttpResponseMessage initialResp = await publicClient.GetAsync($"/api/v1/catalog/listings/{published.ProductId:D}", ct);
        Assert.Equal(HttpStatusCode.OK, initialResp.StatusCode);
        GetListingDetailsResponse? initialDetails = await initialResp.Content.ReadFromJsonAsync<GetListingDetailsResponse>(WebJsonOptions, ct);
        Assert.NotNull(initialDetails);
        Assert.Equal(published.ProductId, initialDetails.Listing.ListingId);
        Assert.Null(initialDetails.Listing.MinPriceMinor);
        Assert.False(initialDetails.Listing.InStock);
        Assert.Equal(0, initialDetails.Listing.TotalAvailableQuantity);

        // 3. Publish PriceChanged (v5) -> updates display price + min_price_minor & purges Redis cache tag.
        Guid priceEventId = Guid.CreateVersion7();
        PriceChangedIntegrationEvent priceChanged = new(
            priceEventId,
            DateTimeOffset.UtcNow,
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            storeId,
            skuId,
            PreviousUnitPriceMinorUnits: null,
            NewUnitPriceMinorUnits: 499_900,
            CurrencyCode: "EGP");

        IntegrationEventEnvelope priceEnvelope = IntegrationEventEnvelope.Create(
            priceEventId,
            PricingEventTypes.PriceChanged,
            version: 1,
            priceChanged.OccurredAt,
            correlationId: Guid.CreateVersion7().ToString("D"),
            causationId: null,
            traceParent: null,
            aggregateId: skuId.ToString("D"),
            aggregateVersion: 5,
            payload: JsonSerializer.Serialize(priceChanged, WebJsonOptions));

        await fixture.PublishRawEnvelopeToPricingAsync(priceEnvelope, ct);
        await fixture.WaitForCatalogInboxProcessedAsync(priceEventId, TimeSpan.FromSeconds(15), ct);

        bool priceUpdated = await CatalogIntegrationFixture.PollUntilAsync(
            async () =>
            {
                using HttpResponseMessage r = await publicClient.GetAsync($"/api/v1/catalog/listings/{published.ProductId:D}", ct);
                if (r.StatusCode != HttpStatusCode.OK)
                {
                    return false;
                }

                GetListingDetailsResponse? body = await r.Content.ReadFromJsonAsync<GetListingDetailsResponse>(WebJsonOptions, ct);
                return body?.Listing.MinPriceMinor == 499_900;
            },
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(100),
            ct);
        Assert.True(priceUpdated, "Expected GetListingDetails to reflect PriceChanged after Redis tag invalidation.");

        // 4. Stale PriceChanged (v2 < 5) and duplicate EventId must NOT overwrite 499_900.
        PriceChangedIntegrationEvent stalePrice = priceChanged with
        {
            EventId = Guid.CreateVersion7(),
            NewUnitPriceMinorUnits = 111_100
        };
        IntegrationEventEnvelope staleEnvelope = IntegrationEventEnvelope.Create(
            stalePrice.EventId,
            PricingEventTypes.PriceChanged,
            version: 1,
            stalePrice.OccurredAt,
            correlationId: priceEnvelope.CorrelationId,
            causationId: null,
            traceParent: null,
            aggregateId: skuId.ToString("D"),
            aggregateVersion: 2,
            payload: JsonSerializer.Serialize(stalePrice, WebJsonOptions));
        await fixture.PublishRawEnvelopeToPricingAsync(staleEnvelope, ct);
        await fixture.PublishRawEnvelopeToPricingAsync(priceEnvelope, ct); // duplicate inbox EventId
        await fixture.WaitForCatalogInboxProcessedAsync(stalePrice.EventId, TimeSpan.FromSeconds(15), ct);
        await fixture.WaitForQueueDrainedAsync(CatalogConsumers.PricingQueueName, TimeSpan.FromSeconds(10), ct);

        using HttpResponseMessage afterStaleResp = await publicClient.GetAsync($"/api/v1/catalog/listings/{published.ProductId:D}", ct);
        GetListingDetailsResponse? afterStale = await afterStaleResp.Content.ReadFromJsonAsync<GetListingDetailsResponse>(WebJsonOptions, ct);
        Assert.NotNull(afterStale);
        Assert.Equal(499_900, afterStale.Listing.MinPriceMinor);

        // Verify inbox deduplication persisted priceEventId exactly once.
        await using (NpgsqlConnection conn = await fixture.OpenDbConnectionAsync(ct))
        {
            int inboxCount = await conn.QuerySingleAsync<int>(
                new CommandDefinition(
                    """SELECT COUNT(*)::int FROM "catalog".inbox_messages WHERE event_id = @EventId;""",
                    new { EventId = priceEventId },
                    cancellationToken: ct));
            Assert.Equal(1, inboxCount);
        }

        // 5. Publish StockAdjusted (v6) -> updates available_quantity = 8 & invalidates cache.
        StockAdjustedIntegrationEvent stockAdjusted = new(
            Guid.CreateVersion7(),
            DateTimeOffset.UtcNow,
            Guid.CreateVersion7(),
            storeId,
            skuId,
            Delta: 8,
            OnHandAfter: 8,
            AvailableAfter: 8,
            Reason: "Restock");
        IntegrationEventEnvelope stockEnvelope = IntegrationEventEnvelope.Create(
            stockAdjusted.EventId,
            InventoryEventTypes.StockAdjusted,
            version: 1,
            stockAdjusted.OccurredAt,
            correlationId: Guid.CreateVersion7().ToString("D"),
            causationId: null,
            traceParent: null,
            aggregateId: skuId.ToString("D"),
            aggregateVersion: 6,
            payload: JsonSerializer.Serialize(stockAdjusted, WebJsonOptions));

        await fixture.PublishRawEnvelopeToInventoryAsync(stockEnvelope, ct);
        await fixture.WaitForCatalogInboxProcessedAsync(stockAdjusted.EventId, TimeSpan.FromSeconds(15), ct);

        bool stockUpdated = await CatalogIntegrationFixture.PollUntilAsync(
            async () =>
            {
                using HttpResponseMessage r = await publicClient.GetAsync($"/api/v1/catalog/listings/{published.ProductId:D}", ct);
                GetListingDetailsResponse? body = await r.Content.ReadFromJsonAsync<GetListingDetailsResponse>(WebJsonOptions, ct);
                return body?.Listing.TotalAvailableQuantity == 8 && body.Listing.InStock;
            },
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(100),
            ct);
        Assert.True(stockUpdated, "Expected GetListingDetails to reflect StockAdjusted availability.");

        // 6. Publish ReservationReleased (v9) -> queries IInventoryApi, updates availability to 12 & invalidates cache.
        Guid reservationId = Guid.CreateVersion7();
        Guid orderGroupId = Guid.CreateVersion7();
        fixture.ConfigureInventoryReservation(
            new ReservationDto(
                reservationId,
                orderGroupId,
                Guid.CreateVersion7(),
                "Released",
                DateTimeOffset.UtcNow.AddMinutes(-5),
                DateTimeOffset.UtcNow,
                null,
                DateTimeOffset.UtcNow,
                null,
                "CheckoutCancelled",
                [new ReservationLineDto(Guid.CreateVersion7(), Guid.CreateVersion7(), skuId, 4)]),
            [new StockItemDto(Guid.CreateVersion7(), storeId, skuId, Guid.CreateVersion7(), published.Variants[0].Sku, 12, 0, 12, 1, true, DateTimeOffset.UtcNow)]);

        ReservationReleasedIntegrationEvent released = new(
            Guid.CreateVersion7(),
            DateTimeOffset.UtcNow,
            reservationId,
            orderGroupId,
            "CheckoutCancelled");
        IntegrationEventEnvelope releaseEnvelope = IntegrationEventEnvelope.Create(
            released.EventId,
            InventoryEventTypes.ReservationReleased,
            version: 1,
            released.OccurredAt,
            correlationId: Guid.CreateVersion7().ToString("D"),
            causationId: null,
            traceParent: null,
            aggregateId: reservationId.ToString("D"),
            aggregateVersion: 9,
            payload: JsonSerializer.Serialize(released, WebJsonOptions));

        await fixture.PublishRawEnvelopeToInventoryAsync(releaseEnvelope, ct);
        await fixture.WaitForCatalogInboxProcessedAsync(released.EventId, TimeSpan.FromSeconds(15), ct);

        bool releaseUpdated = await CatalogIntegrationFixture.PollUntilAsync(
            async () =>
            {
                using HttpResponseMessage r = await publicClient.GetAsync($"/api/v1/catalog/listings/{published.ProductId:D}", ct);
                GetListingDetailsResponse? body = await r.Content.ReadFromJsonAsync<GetListingDetailsResponse>(WebJsonOptions, ct);
                return body?.Listing.TotalAvailableQuantity == 12;
            },
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(100),
            ct);
        Assert.True(releaseUpdated, "Expected GetListingDetails to reflect ReservationReleased availability.");

        // 7. GetCategoryTree caches in Redis and invalidates on new category creation.
        using HttpResponseMessage tree1Resp = await publicClient.GetAsync("/api/v1/catalog/categories/tree", ct);
        Assert.Equal(HttpStatusCode.OK, tree1Resp.StatusCode);
        GetCategoryTreeResponse? tree1 = await tree1Resp.Content.ReadFromJsonAsync<GetCategoryTreeResponse>(WebJsonOptions, ct);
        Assert.NotNull(tree1);
        int initialCount = tree1.Categories.Count;

        CategoryDto newCategory = await fixture.CreateCategoryAsync(
            adminUserId,
            $"fresh-cat-{Guid.NewGuid():N}",
            ct);

        using HttpResponseMessage tree2Resp = await publicClient.GetAsync("/api/v1/catalog/categories/tree", ct);
        Assert.Equal(HttpStatusCode.OK, tree2Resp.StatusCode);
        GetCategoryTreeResponse? tree2 = await tree2Resp.Content.ReadFromJsonAsync<GetCategoryTreeResponse>(WebJsonOptions, ct);
        Assert.NotNull(tree2);
        Assert.Equal(initialCount + 1, tree2.Categories.Count);
        Assert.Contains(tree2.Categories, c => c.Id == newCategory.Id);
    }
}

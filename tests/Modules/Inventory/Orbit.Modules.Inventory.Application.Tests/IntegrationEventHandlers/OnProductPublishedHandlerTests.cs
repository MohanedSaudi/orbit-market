using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Application.IntegrationEventHandlers;
using Orbit.Modules.Inventory.Domain.StockItems;

namespace Orbit.Modules.Inventory.Application.Tests.IntegrationEventHandlers;

public sealed class OnProductPublishedHandlerTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandleAsync_CreatesDefaultWarehouseAndZeroStockItems_Idempotently()
    {
        FakeTimeProvider clock = new(BaseTime);
        FakeWarehouseRepository warehouseRepo = new();
        FakeStockItemRepository stockRepo = new();

        OnProductPublishedHandler handler = new(
            warehouseRepo,
            stockRepo,
            clock,
            NullLogger<OnProductPublishedHandler>.Instance);

        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid variant1 = Guid.CreateVersion7(BaseTime);
        Guid variant2 = Guid.CreateVersion7(BaseTime);

        ProductPublishedIntegrationEvent evt = new(
            Guid.CreateVersion7(BaseTime),
            BaseTime,
            Guid.CreateVersion7(BaseTime),
            storeId,
            Guid.CreateVersion7(BaseTime),
            "منتج",
            "Product",
            [
                new PublishedVariantItem(variant1, "SKU-A", "أحمر", "Red"),
                new PublishedVariantItem(variant2, "SKU-B", "أزرق", "Blue"),
            ]);

        ConsumeContext<ProductPublishedIntegrationEvent> context = CreateContext(evt);
        await handler.HandleAsync(context, TestContext.Current.CancellationToken);

        Assert.Single(warehouseRepo.Items);
        Assert.True(warehouseRepo.Items[0].IsDefault);
        Assert.Equal("DEFAULT", warehouseRepo.Items[0].Code);
        Assert.Equal(2, stockRepo.Items.Count);
        Assert.All(stockRepo.Items, static s =>
        {
            Assert.Equal(0, s.OnHand.Value);
            Assert.Equal(0, s.Reserved.Value);
            Assert.True(s.IsActive);
        });

        // Deactivate one SKU and republish -> must reactivate without creating duplicates
        stockRepo.Items[0].Deactivate(clock);
        await handler.HandleAsync(context, TestContext.Current.CancellationToken);

        Assert.Single(warehouseRepo.Items);
        Assert.Equal(2, stockRepo.Items.Count);
        Assert.All(stockRepo.Items, static s => Assert.True(s.IsActive));
    }

    [Fact]
    public async Task HandleAsync_WithEmptyStoreId_ThrowsNonRetryableIntegrationEventException()
    {
        FakeTimeProvider clock = new(BaseTime);
        OnProductPublishedHandler handler = new(
            new FakeWarehouseRepository(),
            new FakeStockItemRepository(),
            clock,
            NullLogger<OnProductPublishedHandler>.Instance);

        ProductPublishedIntegrationEvent evt = new(
            Guid.CreateVersion7(BaseTime),
            BaseTime,
            Guid.CreateVersion7(BaseTime),
            Guid.Empty,
            Guid.CreateVersion7(BaseTime),
            "منتج",
            "Product",
            [new PublishedVariantItem(Guid.CreateVersion7(BaseTime), "SKU-A", "أحمر", "Red")]);

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(
            () => handler.HandleAsync(CreateContext(evt), TestContext.Current.CancellationToken));
    }

    private static ConsumeContext<ProductPublishedIntegrationEvent> CreateContext(
        ProductPublishedIntegrationEvent message) =>
        new(
            Message: message,
            EventId: message.EventId,
            EventType: CatalogEventTypes.ProductPublished,
            Version: 1,
            OccurredAt: message.OccurredAt,
            AggregateId: message.ProductId.ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);
}

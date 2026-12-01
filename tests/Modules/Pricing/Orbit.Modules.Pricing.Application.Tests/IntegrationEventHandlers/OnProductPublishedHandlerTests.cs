using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Application.IntegrationEventHandlers;
using Orbit.Modules.Pricing.Domain.PriceLists;

namespace Orbit.Modules.Pricing.Application.Tests.IntegrationEventHandlers;

public sealed class OnProductPublishedHandlerTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandleAsync_CreatesDefaultPriceListAndEntriesWithExemptSupport()
    {
        FakeTimeProvider clock = new(BaseTime);
        InMemoryPriceListRepository repository = new();
        Guid exemptCategoryId = Guid.CreateVersion7(BaseTime);
        PricingPolicyOptions options = new()
        {
            DefaultTaxRate = 0.14m,
            DefaultFlatShippingFeeMinorUnits = 5000,
            VatExemptCategoryIds = [exemptCategoryId],
        };
        OnProductPublishedHandler handler = new(
            repository,
            options,
            clock,
            NullLogger<OnProductPublishedHandler>.Instance);

        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid productId = Guid.CreateVersion7(BaseTime);
        Guid variant1 = Guid.CreateVersion7(BaseTime);
        Guid variant2 = Guid.CreateVersion7(BaseTime);

        ProductPublishedIntegrationEvent message = new(
            EventId: Guid.CreateVersion7(BaseTime),
            OccurredAt: BaseTime,
            ProductId: productId,
            StoreId: storeId,
            CategoryId: exemptCategoryId,
            TitleAr: "كتاب",
            TitleEn: "Book",
            Variants:
            [
                new PublishedVariantItem(variant1, "BOOK-01", "غلاف ورقي", "Paperback"),
                new PublishedVariantItem(variant2, "BOOK-02", "غلاف مقوى", "Hardcover"),
            ]);

        await handler.HandleAsync(CreateContext(message), TestContext.Current.CancellationToken);

        PriceList list = Assert.Single(repository.All);
        Assert.Equal(storeId, list.StoreId);
        Assert.Equal(5000, list.FlatShippingFee.MinorUnits);
        Assert.Equal(2, list.Entries.Count);
        Assert.All(list.Entries, entry =>
        {
            Assert.False(entry.IsPriced);
            Assert.Equal(0, entry.UnitPrice.MinorUnits);
            Assert.Equal(0.00m, entry.TaxRate);
        });
    }

    [Fact]
    public async Task HandleAsync_DuplicateProductPublished_PreservesExistingVendorPrice()
    {
        FakeTimeProvider clock = new(BaseTime);
        InMemoryPriceListRepository repository = new();
        OnProductPublishedHandler handler = new(
            repository,
            new PricingPolicyOptions(),
            clock,
            NullLogger<OnProductPublishedHandler>.Instance);

        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid variantId = Guid.CreateVersion7(BaseTime);
        ProductPublishedIntegrationEvent message = new(
            Guid.CreateVersion7(BaseTime),
            BaseTime,
            Guid.CreateVersion7(BaseTime),
            storeId,
            Guid.CreateVersion7(BaseTime),
            "قميص",
            "Shirt",
            [new PublishedVariantItem(variantId, "SHIRT-01", "أبيض", "White")]);

        await handler.HandleAsync(CreateContext(message), TestContext.Current.CancellationToken);

        PriceList list = Assert.Single(repository.All);
        list.SetPrice(SkuId.From(variantId), Money.FromMinorUnits(25000, Currency.Egp).Value, null, clock);

        await handler.HandleAsync(CreateContext(message), TestContext.Current.CancellationToken);

        PriceEntry entry = Assert.Single(list.Entries);
        Assert.True(entry.IsPriced);
        Assert.Equal(25000, entry.UnitPrice.MinorUnits);
        Assert.Equal(0.14m, entry.TaxRate);
    }

    [Fact]
    public async Task HandleAsync_WithEmptyStoreId_ThrowsNonRetryableException()
    {
        FakeTimeProvider clock = new(BaseTime);
        OnProductPublishedHandler handler = new(
            new InMemoryPriceListRepository(),
            new PricingPolicyOptions(),
            clock,
            NullLogger<OnProductPublishedHandler>.Instance);

        ProductPublishedIntegrationEvent invalid = new(
            Guid.CreateVersion7(BaseTime),
            BaseTime,
            Guid.CreateVersion7(BaseTime),
            Guid.Empty,
            Guid.CreateVersion7(BaseTime),
            "خطأ",
            "Invalid",
            [new PublishedVariantItem(Guid.CreateVersion7(BaseTime), "BAD-01", "أ", "A")]);

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            handler.HandleAsync(CreateContext(invalid), TestContext.Current.CancellationToken));
    }

    private static ConsumeContext<ProductPublishedIntegrationEvent> CreateContext(
        ProductPublishedIntegrationEvent message) =>
        new(
            Message: message,
            EventId: message.EventId,
            EventType: CatalogEventTypes.ProductPublished,
            Version: 1,
            OccurredAt: message.OccurredAt,
            AggregateId: message.ProductId.ToString(),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);
}

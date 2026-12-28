using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Catalog.Application.IntegrationEventHandlers;
using Orbit.Modules.Catalog.Application.Products.SearchListings;
using Orbit.Modules.Catalog.Infrastructure.Messaging;
using Orbit.Modules.Inventory.Contracts;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;

namespace Orbit.Modules.Catalog.Application.Tests.IntegrationEventHandlers;

public sealed class CatalogReadCopyConsumersTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task OnPriceChanged_UpdatesReadCopyAndInvalidatesTags_WhileRejectingStaleAggregateVersion()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid productId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid categoryId = Guid.CreateVersion7();
        Guid skuId = Guid.CreateVersion7();

        InMemoryListingReadCopyRepository repo = new();
        repo.SeedSku(skuId, productId, storeId, categoryId);
        RecordingListingCacheInvalidator invalidator = new();

        OnPriceChangedHandler handler = new(
            repo,
            invalidator,
            NullLogger<OnPriceChangedHandler>.Instance);

        PriceChangedIntegrationEvent initialEvent = new(
            Guid.CreateVersion7(),
            FixedNow,
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            storeId,
            skuId,
            PreviousUnitPriceMinorUnits: null,
            NewUnitPriceMinorUnits: 250_000,
            CurrencyCode: "EGP");

        await handler.HandleAsync(
            CreateContext(initialEvent, PricingEventTypes.PriceChanged, skuId, aggregateVersion: 5),
            ct);

        InMemorySkuState state = repo.GetState(skuId);
        Assert.Equal(250_000, state.DisplayPriceMinor);
        Assert.Equal("EGP", state.Currency);
        Assert.Equal(5, state.PriceAggregateVersion);
        Assert.Single(invalidator.InvalidatedProducts);
        Assert.Equal((productId, storeId, (Guid?)categoryId), invalidator.InvalidatedProducts[0]);

        // Stale AggregateVersion (3 < 5) must be ignored and must NOT purge Redis cache tags.
        PriceChangedIntegrationEvent staleEvent = new(
            Guid.CreateVersion7(),
            FixedNow.AddMinutes(1),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            storeId,
            skuId,
            PreviousUnitPriceMinorUnits: 250_000,
            NewUnitPriceMinorUnits: 199_900,
            CurrencyCode: "EGP");

        await handler.HandleAsync(
            CreateContext(staleEvent, PricingEventTypes.PriceChanged, skuId, aggregateVersion: 3),
            ct);

        Assert.Equal(250_000, state.DisplayPriceMinor);
        Assert.Equal(5, state.PriceAggregateVersion);
        Assert.Single(invalidator.InvalidatedProducts);

        // Invalid payload throws NonRetryableIntegrationEventException.
        PriceChangedIntegrationEvent invalidCurrency = initialEvent with { CurrencyCode = "INVALID" };
        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(() =>
            handler.HandleAsync(CreateContext(invalidCurrency, PricingEventTypes.PriceChanged, skuId, aggregateVersion: 6), ct));
    }

    [Fact]
    public async Task OnStockAdjusted_UpdatesAvailabilityAndInvalidatesTags_WhileRejectingStaleAggregateVersion()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid productId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid categoryId = Guid.CreateVersion7();
        Guid skuId = Guid.CreateVersion7();

        InMemoryListingReadCopyRepository repo = new();
        repo.SeedSku(skuId, productId, storeId, categoryId);
        RecordingListingCacheInvalidator invalidator = new();

        OnStockAdjustedHandler handler = new(
            repo,
            invalidator,
            NullLogger<OnStockAdjustedHandler>.Instance);

        StockAdjustedIntegrationEvent restock = new(
            Guid.CreateVersion7(),
            FixedNow,
            Guid.CreateVersion7(),
            storeId,
            skuId,
            Delta: 12,
            OnHandAfter: 12,
            AvailableAfter: 10,
            Reason: "Restock");

        await handler.HandleAsync(
            CreateContext(restock, InventoryEventTypes.StockAdjusted, skuId, aggregateVersion: 8),
            ct);

        InMemorySkuState state = repo.GetState(skuId);
        Assert.Equal(10, state.AvailableQuantity);
        Assert.Equal(8, state.StockAggregateVersion);
        Assert.Single(invalidator.InvalidatedProducts);

        // Stale event (4 < 8) is ignored.
        StockAdjustedIntegrationEvent staleAdjust = restock with { EventId = Guid.CreateVersion7(), AvailableAfter = 0 };
        await handler.HandleAsync(
            CreateContext(staleAdjust, InventoryEventTypes.StockAdjusted, skuId, aggregateVersion: 4),
            ct);

        Assert.Equal(10, state.AvailableQuantity);
        Assert.Equal(8, state.StockAggregateVersion);
        Assert.Single(invalidator.InvalidatedProducts);
    }

    [Fact]
    public async Task OnReservationReleased_RefreshesMultiSkuAvailabilityViaInventoryApi_AndRespectsStaleVersion()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid productId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid categoryId = Guid.CreateVersion7();
        Guid sku1 = Guid.CreateVersion7();
        Guid sku2 = Guid.CreateVersion7();
        Guid reservationId = Guid.CreateVersion7();
        Guid orderGroupId = Guid.CreateVersion7();

        InMemoryListingReadCopyRepository repo = new();
        repo.SeedSku(sku1, productId, storeId, categoryId, availableQuantity: 2, stockVersion: 5);
        repo.SeedSku(sku2, productId, storeId, categoryId, availableQuantity: 1, stockVersion: 12);
        RecordingListingCacheInvalidator invalidator = new();

        StubInventoryApi inventoryApi = new(
            new ReservationDto(
                reservationId,
                orderGroupId,
                Guid.CreateVersion7(),
                "Released",
                FixedNow.AddMinutes(-10),
                FixedNow,
                null,
                FixedNow,
                null,
                "CheckoutExpired",
                [
                    new ReservationLineDto(Guid.CreateVersion7(), Guid.CreateVersion7(), sku1, 3),
                    new ReservationLineDto(Guid.CreateVersion7(), Guid.CreateVersion7(), sku2, 4)
                ]),
            [
                new StockItemDto(Guid.CreateVersion7(), storeId, sku1, Guid.CreateVersion7(), "SKU-1", 5, 0, 5, 1, true, FixedNow),
                new StockItemDto(Guid.CreateVersion7(), storeId, sku2, Guid.CreateVersion7(), "SKU-2", 5, 0, 5, 1, true, FixedNow)
            ]);

        OnReservationReleasedHandler handler = new(
            inventoryApi,
            repo,
            invalidator,
            NullLogger<OnReservationReleasedHandler>.Instance);

        ReservationReleasedIntegrationEvent released = new(
            Guid.CreateVersion7(),
            FixedNow,
            reservationId,
            orderGroupId,
            "CheckoutExpired");

        // AggregateVersion 10 is newer than sku1 (5) -> updates sku1, but stale for sku2 (12) -> ignores sku2.
        await handler.HandleAsync(
            CreateContext(released, InventoryEventTypes.ReservationReleased, reservationId, aggregateVersion: 10),
            ct);

        Assert.Equal(5, repo.GetState(sku1).AvailableQuantity);
        Assert.Equal(10, repo.GetState(sku1).StockAggregateVersion);
        Assert.Equal(1, repo.GetState(sku2).AvailableQuantity);
        Assert.Equal(12, repo.GetState(sku2).StockAggregateVersion);
        Assert.Single(invalidator.InvalidatedProducts);
    }

    [Fact]
    public void CatalogConsumers_RegistersPricingAndInventoryQueuesAndEventTypes()
    {
        ServiceCollection services = new();
        services.AddCatalogConsumers();

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterCatalogConsumedEvents();

        Assert.Contains(services, d => d.ServiceType == typeof(IIntegrationEventHandler<PriceChangedIntegrationEvent>) && d.ImplementationType == typeof(OnPriceChangedHandler));
        Assert.Contains(services, d => d.ServiceType == typeof(IIntegrationEventHandler<StockAdjustedIntegrationEvent>) && d.ImplementationType == typeof(OnStockAdjustedHandler));
        Assert.Contains(services, d => d.ServiceType == typeof(IIntegrationEventHandler<ReservationReleasedIntegrationEvent>) && d.ImplementationType == typeof(OnReservationReleasedHandler));

        ConsumerQueueRegistration[] queues =
        [
            .. services.Select(d => d.ImplementationInstance).OfType<ConsumerQueueRegistration>(),
        ];

        ConsumerQueueRegistration pricingQueue = Assert.Single(queues, q => q.QueueName == CatalogConsumers.PricingQueueName);
        Assert.Equal("pricing", pricingQueue.PublisherModule);
        Assert.Contains(PricingEventTypes.PriceChanged, pricingQueue.RoutingKeys);

        ConsumerQueueRegistration inventoryQueue = Assert.Single(queues, q => q.QueueName == CatalogConsumers.InventoryQueueName);
        Assert.Equal("inventory", inventoryQueue.PublisherModule);
        Assert.Contains(InventoryEventTypes.StockAdjusted, inventoryQueue.RoutingKeys);
        Assert.Contains(InventoryEventTypes.ReservationReleased, inventoryQueue.RoutingKeys);

        Assert.True(registry.TryResolve(PricingEventTypes.PriceChanged, 1, out Type? priceType));
        Assert.Equal(typeof(PriceChangedIntegrationEvent), priceType);
        Assert.True(registry.TryResolve(InventoryEventTypes.StockAdjusted, 1, out Type? stockType));
        Assert.Equal(typeof(StockAdjustedIntegrationEvent), stockType);
        Assert.True(registry.TryResolve(InventoryEventTypes.ReservationReleased, 1, out Type? releasedType));
        Assert.Equal(typeof(ReservationReleasedIntegrationEvent), releasedType);
    }

    [Fact]
    public async Task OnPriceChanged_WithPostCommitScheduler_DefersCacheInvalidationUntilPostCommit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid productId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        Guid categoryId = Guid.CreateVersion7();
        Guid skuId = Guid.CreateVersion7();

        InMemoryListingReadCopyRepository repo = new();
        repo.SeedSku(skuId, productId, storeId, categoryId);
        RecordingListingCacheInvalidator invalidator = new();
        RecordingPostCommitScheduler postCommit = new();

        OnPriceChangedHandler handler = new(
            repo,
            invalidator,
            NullLogger<OnPriceChangedHandler>.Instance,
            postCommit);

        PriceChangedIntegrationEvent priceChanged = new(
            Guid.CreateVersion7(),
            FixedNow,
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            storeId,
            skuId,
            PreviousUnitPriceMinorUnits: null,
            NewUnitPriceMinorUnits: 310_000,
            CurrencyCode: "EGP");

        await handler.HandleAsync(
            CreateContext(priceChanged, PricingEventTypes.PriceChanged, skuId, aggregateVersion: 4),
            ct);

        Assert.Empty(invalidator.InvalidatedProducts);
        Assert.Single(postCommit.Callbacks);

        await postCommit.Callbacks[0](ct);

        Assert.Single(invalidator.InvalidatedProducts);
        Assert.Equal((productId, storeId, (Guid?)categoryId), invalidator.InvalidatedProducts[0]);
    }

    private sealed class RecordingPostCommitScheduler : IConsumerPostCommitScheduler
    {
        public List<Func<CancellationToken, Task>> Callbacks { get; } = [];

        public void Enqueue(Func<CancellationToken, Task> action) => Callbacks.Add(action);
    }

    private static ConsumeContext<TEvent> CreateContext<TEvent>(
        TEvent message,
        string eventType,
        Guid aggregateId,
        long aggregateVersion)
        where TEvent : class =>
        new(
            message,
            Guid.CreateVersion7(),
            eventType,
            Version: 1,
            FixedNow,
            aggregateId.ToString("D"),
            aggregateVersion,
            CorrelationId: Guid.CreateVersion7().ToString("D"),
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private sealed class InMemorySkuState(
        Guid productId,
        Guid storeId,
        Guid categoryId,
        int availableQuantity,
        long stockVersion)
    {
        public Guid ProductId { get; } = productId;
        public Guid StoreId { get; } = storeId;
        public Guid CategoryId { get; } = categoryId;
        public long? DisplayPriceMinor { get; set; }
        public string Currency { get; set; } = "EGP";
        public int AvailableQuantity { get; set; } = availableQuantity;
        public long PriceAggregateVersion { get; set; }
        public long StockAggregateVersion { get; set; } = stockVersion;
    }

    private sealed class InMemoryListingReadCopyRepository : IListingReadCopyRepository
    {
        private readonly Dictionary<Guid, InMemorySkuState> _skus = [];

        public void SeedSku(
            Guid skuId,
            Guid productId,
            Guid storeId,
            Guid categoryId,
            int availableQuantity = 0,
            long stockVersion = 0) =>
            _skus[skuId] = new InMemorySkuState(productId, storeId, categoryId, availableQuantity, stockVersion);

        public InMemorySkuState GetState(Guid skuId) => _skus[skuId];

        public Task<ListingReadCopyUpdateResult> ApplyPriceChangeAsync(
            Guid skuId,
            Guid storeId,
            long newUnitPriceMinorUnits,
            string currencyCode,
            long aggregateVersion,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_skus.TryGetValue(skuId, out InMemorySkuState? state) || state.StoreId != storeId)
            {
                return Task.FromResult(new ListingReadCopyUpdateResult(
                    ListingReadCopyUpdateStatus.NotFound,
                    null,
                    null,
                    null,
                    0));
            }

            if (aggregateVersion > 0 && state.PriceAggregateVersion > 0 && aggregateVersion < state.PriceAggregateVersion)
            {
                return Task.FromResult(new ListingReadCopyUpdateResult(
                    ListingReadCopyUpdateStatus.IgnoredStale,
                    state.ProductId,
                    state.StoreId,
                    state.CategoryId,
                    state.PriceAggregateVersion));
            }

            state.DisplayPriceMinor = newUnitPriceMinorUnits;
            state.Currency = currencyCode;
            state.PriceAggregateVersion = aggregateVersion;
            return Task.FromResult(new ListingReadCopyUpdateResult(
                ListingReadCopyUpdateStatus.Updated,
                state.ProductId,
                state.StoreId,
                state.CategoryId,
                state.PriceAggregateVersion));
        }

        public Task<ListingReadCopyUpdateResult> ApplyStockAvailabilityAsync(
            Guid skuId,
            Guid storeId,
            int availableAfter,
            long aggregateVersion,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_skus.TryGetValue(skuId, out InMemorySkuState? state) || state.StoreId != storeId)
            {
                return Task.FromResult(new ListingReadCopyUpdateResult(
                    ListingReadCopyUpdateStatus.NotFound,
                    null,
                    null,
                    null,
                    0));
            }

            if (aggregateVersion > 0 && state.StockAggregateVersion > 0 && aggregateVersion < state.StockAggregateVersion)
            {
                return Task.FromResult(new ListingReadCopyUpdateResult(
                    ListingReadCopyUpdateStatus.IgnoredStale,
                    state.ProductId,
                    state.StoreId,
                    state.CategoryId,
                    state.StockAggregateVersion));
            }

            state.AvailableQuantity = availableAfter;
            state.StockAggregateVersion = aggregateVersion;
            return Task.FromResult(new ListingReadCopyUpdateResult(
                ListingReadCopyUpdateStatus.Updated,
                state.ProductId,
                state.StoreId,
                state.CategoryId,
                state.StockAggregateVersion));
        }

        public Task<ListingReadCopyUpdateResult> ApplyReviewPublishedAsync(
            Guid productId,
            Guid storeId,
            Guid reviewId,
            int rating,
            CancellationToken cancellationToken)
            => Task.FromResult(new ListingReadCopyUpdateResult(ListingReadCopyUpdateStatus.Updated, productId, storeId, null, 1));
    }

    private sealed class RecordingListingCacheInvalidator : IListingCacheInvalidator
    {
        public List<(Guid ProductId, Guid StoreId, Guid? CategoryId)> InvalidatedProducts { get; } = [];

        public Task<long> InvalidateTagsAsync(IReadOnlyCollection<string> tags, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(0L);
        }

        public Task<long> InvalidateProductAsync(
            Guid productId,
            Guid storeId,
            Guid? categoryId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            InvalidatedProducts.Add((productId, storeId, categoryId));
            return Task.FromResult(1L);
        }
    }

    private sealed class StubInventoryApi(
        ReservationDto? reservation,
        IReadOnlyList<StockItemDto> stockItems) : IInventoryApi
    {
        public Task<StockItemDto?> GetStockAsync(Guid skuId, CancellationToken cancellationToken) =>
            Task.FromResult(stockItems.FirstOrDefault(s => s.SkuId == skuId));

        public Task<IReadOnlyList<StockItemDto>> GetStockBySkuIdsAsync(
            IReadOnlyCollection<Guid> skuIds,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<StockItemDto> filtered = [.. stockItems.Where(s => skuIds.Contains(s.SkuId))];
            return Task.FromResult(filtered);
        }

        public Task<ReserveStockResultDto> ReserveStockAsync(ReserveStockRequestDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ReservationOperationResultDto> CommitReservationAsync(Guid reservationId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ReservationOperationResultDto> ReleaseReservationAsync(Guid reservationId, string reason, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ReservationDto?> GetReservationAsync(Guid reservationId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(reservation is not null && reservation.ReservationId == reservationId ? reservation : null);
        }
    }
}

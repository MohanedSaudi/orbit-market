using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.Modules.Catalog.Application.IntegrationEventHandlers;
using Orbit.Modules.Catalog.Application.StoreCopies.GetStoreSummary;
using Orbit.Modules.Catalog.Application.StoreCopies.RefreshStoreSummary;
using Orbit.Modules.Catalog.Application.Tests.TestDoubles;
using Orbit.Modules.Catalog.Contracts.Dtos;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Catalog.Domain.Categories;
using Orbit.Modules.Catalog.Domain.Products;
using Orbit.Modules.Catalog.Domain.StoreCopies;
using Orbit.Modules.Catalog.Infrastructure.Messaging;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Catalog.Application.Tests.IntegrationEventHandlers;

public sealed class VendorEventConsumersTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 1, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task OnVendorApprovedAndProfileChanged_UpsertStoreSummaryAndIgnoreStaleVersions()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(FixedNow);
        InMemoryStoreSummaryRepository storeSummaries = new();

        OnVendorApprovedHandler approvedHandler = new(
            storeSummaries,
            timeProvider,
            NullLogger<OnVendorApprovedHandler>.Instance);
        OnVendorProfileChangedHandler profileHandler = new(
            storeSummaries,
            timeProvider,
            NullLogger<OnVendorProfileChangedHandler>.Instance);

        Guid storeId = Guid.CreateVersion7();
        Guid ownerId = Guid.CreateVersion7();
        Guid appId = Guid.CreateVersion7();

        // 1. VendorApproved v1 creates active StoreSummary.
        VendorApprovedIntegrationEvent approvedEvent = new(
            Guid.CreateVersion7(),
            timeProvider.GetUtcNow(),
            storeId,
            ownerId,
            appId,
            "Cairo Electronics");

        await approvedHandler.HandleAsync(
            CreateContext(approvedEvent, VendorEventTypes.VendorApproved, storeId, aggregateVersion: 1),
            ct);

        StoreSummary? created = await storeSummaries.GetByIdAsync(StoreSummaryId.From(storeId), ct);
        Assert.NotNull(created);
        Assert.Equal("Cairo Electronics", created.Name);
        Assert.Null(created.NameAr);
        Assert.True(created.IsActive);
        Assert.Equal(1, created.SourceAggregateVersion);
        Assert.Empty(created.DomainEvents);

        // 2. VendorProfileChanged v5 updates name & Arabic name.
        timeProvider.Advance(TimeSpan.FromMinutes(2));
        VendorProfileChangedIntegrationEvent newerProfile = new(
            Guid.CreateVersion7(),
            timeProvider.GetUtcNow(),
            storeId,
            "Cairo Electronics Plus",
            "إلكترونيات القاهرة بلس");

        await profileHandler.HandleAsync(
            CreateContext(newerProfile, VendorEventTypes.VendorProfileChanged, storeId, aggregateVersion: 5),
            ct);

        StoreSummary? updated = await storeSummaries.GetByIdAsync(StoreSummaryId.From(storeId), ct);
        Assert.NotNull(updated);
        Assert.Equal("Cairo Electronics Plus", updated.Name);
        Assert.Equal("إلكترونيات القاهرة بلس", updated.NameAr);
        Assert.True(updated.IsActive);
        Assert.Equal(5, updated.SourceAggregateVersion);
        Assert.Empty(updated.DomainEvents);

        // 3. Out-of-order VendorProfileChanged v3 (< 5) is safely ignored.
        timeProvider.Advance(TimeSpan.FromMinutes(2));
        VendorProfileChangedIntegrationEvent staleProfile = new(
            Guid.CreateVersion7(),
            timeProvider.GetUtcNow(),
            storeId,
            "Old Stale Name",
            "اسم قديم");

        await profileHandler.HandleAsync(
            CreateContext(staleProfile, VendorEventTypes.VendorProfileChanged, storeId, aggregateVersion: 3),
            ct);

        StoreSummary? afterStale = await storeSummaries.GetByIdAsync(StoreSummaryId.From(storeId), ct);
        Assert.NotNull(afterStale);
        Assert.Equal("Cairo Electronics Plus", afterStale.Name);
        Assert.Equal("إلكترونيات القاهرة بلس", afterStale.NameAr);
        Assert.Equal(5, afterStale.SourceAggregateVersion);

        // 4. Out-of-order VendorApproved v2 (< 5) is also ignored.
        await approvedHandler.HandleAsync(
            CreateContext(approvedEvent, VendorEventTypes.VendorApproved, storeId, aggregateVersion: 2),
            ct);

        Assert.Equal("Cairo Electronics Plus", afterStale.Name);
        Assert.Equal(5, afterStale.SourceAggregateVersion);
    }

    [Fact]
    public async Task OnVendorSuspended_MarksStoreInactive_UnpublishesOnlyPublishedStoreListings_AndEmitsOutboxEvents()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(FixedNow);
        InMemoryStoreSummaryRepository storeSummaries = new();
        InMemoryProductRepository products = new();
        InMemoryCatalogOutbox outbox = new();
        FakeVendorsApi vendorsApi = new();

        Guid targetStoreId = Guid.CreateVersion7();
        Guid otherStoreId = Guid.CreateVersion7();
        Guid reviewerId = Guid.CreateVersion7();

        Category category = CreateElectronicsCategory(timeProvider);
        StoreSummary summary = StoreSummary.Create(
            StoreSummaryId.From(targetStoreId),
            "Delta Gadgets",
            "دلتا جادجتس",
            isActive: true,
            sourceAggregateVersion: 2,
            timeProvider).Value;
        summary.ClearDomainEvents();
        await storeSummaries.AddAsync(summary, ct);

        Product publishedOne = CreateProduct(targetStoreId, category, "delta-phone-1", "SKU-D1", ProductStatus.Published, reviewerId, timeProvider);
        timeProvider.Advance(TimeSpan.FromSeconds(2));
        Product publishedTwo = CreateProduct(targetStoreId, category, "delta-phone-2", "SKU-D2", ProductStatus.Published, reviewerId, timeProvider);
        timeProvider.Advance(TimeSpan.FromSeconds(2));
        Product draftProduct = CreateProduct(targetStoreId, category, "delta-draft", "SKU-D3", ProductStatus.Draft, reviewerId, timeProvider);
        timeProvider.Advance(TimeSpan.FromSeconds(2));
        Product otherStorePublished = CreateProduct(otherStoreId, category, "other-phone", "SKU-O1", ProductStatus.Published, reviewerId, timeProvider);

        await products.AddAsync(publishedOne, ct);
        await products.AddAsync(publishedTwo, ct);
        await products.AddAsync(draftProduct, ct);
        await products.AddAsync(otherStorePublished, ct);

        OnVendorSuspendedHandler suspendHandler = new(
            storeSummaries,
            products,
            products,
            outbox,
            vendorsApi,
            timeProvider,
            NullLogger<OnVendorSuspendedHandler>.Instance);

        // Stale VendorSuspended v1 (< 2) must be ignored completely without unpublishing listings.
        VendorSuspendedIntegrationEvent staleSuspend = new(
            Guid.CreateVersion7(),
            timeProvider.GetUtcNow(),
            targetStoreId,
            "Stale suspension");

        await suspendHandler.HandleAsync(
            CreateContext(staleSuspend, VendorEventTypes.VendorSuspended, targetStoreId, aggregateVersion: 1),
            ct);

        Assert.True(summary.IsActive);
        Assert.Equal(ProductStatus.Published, publishedOne.Status);
        Assert.Empty(outbox.Events);

        // Fresh VendorSuspended v4 marks store inactive, unpublishes both published store listings, and emits ProductUnpublished via outbox.
        timeProvider.Advance(TimeSpan.FromMinutes(1));
        VendorSuspendedIntegrationEvent suspendEvent = new(
            Guid.CreateVersion7(),
            timeProvider.GetUtcNow(),
            targetStoreId,
            "Repeated counterfeit violations");

        await suspendHandler.HandleAsync(
            CreateContext(suspendEvent, VendorEventTypes.VendorSuspended, targetStoreId, aggregateVersion: 4),
            ct);

        Assert.False(summary.IsActive);
        Assert.Equal(4, summary.SourceAggregateVersion);
        Assert.Empty(summary.DomainEvents);

        Assert.Equal(ProductStatus.Unpublished, publishedOne.Status);
        Assert.Equal(ProductStatus.Unpublished, publishedTwo.Status);
        Assert.Equal(ProductStatus.Draft, draftProduct.Status);
        Assert.Equal(ProductStatus.Published, otherStorePublished.Status);

        Assert.Empty(publishedOne.DomainEvents);
        Assert.Empty(publishedTwo.DomainEvents);

        Assert.Equal(2, outbox.Events.Count);
        Assert.All(outbox.Events, e => Assert.Equal(CatalogEventTypes.ProductUnpublished, e.EventType));

        Guid[] unpublishedIds =
        [
            .. outbox.Events
                .Select(e => Assert.IsType<ProductUnpublishedIntegrationEvent>(e.Payload))
                .Select(p => p.ProductId),
        ];

        Assert.Contains(publishedOne.Id.Value, unpublishedIds);
        Assert.Contains(publishedTwo.Id.Value, unpublishedIds);

        foreach (CapturedOutboxEvent evt in outbox.Events)
        {
            ProductUnpublishedIntegrationEvent payload = Assert.IsType<ProductUnpublishedIntegrationEvent>(evt.Payload);
            Assert.Equal(targetStoreId, payload.StoreId);
            Assert.Contains("Repeated counterfeit violations", payload.Reason, StringComparison.Ordinal);
            Assert.Single(payload.VariantIds);
        }
    }

    [Fact]
    public async Task OnVendorReinstated_MarksStoreActiveWithoutAutoRepublishingListings()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(FixedNow);
        InMemoryStoreSummaryRepository storeSummaries = new();
        FakeVendorsApi vendorsApi = new();

        Guid storeId = Guid.CreateVersion7();
        StoreSummary summary = StoreSummary.Create(
            StoreSummaryId.From(storeId),
            "Delta Gadgets",
            "دلتا جادجتس",
            isActive: false,
            sourceAggregateVersion: 4,
            timeProvider).Value;
        summary.ClearDomainEvents();
        await storeSummaries.AddAsync(summary, ct);

        OnVendorReinstatedHandler reinstateHandler = new(
            storeSummaries,
            vendorsApi,
            timeProvider,
            NullLogger<OnVendorReinstatedHandler>.Instance);

        // Stale reinstate v2 (< 4) ignored.
        VendorReinstatedIntegrationEvent staleReinstate = new(Guid.CreateVersion7(), timeProvider.GetUtcNow(), storeId);
        await reinstateHandler.HandleAsync(
            CreateContext(staleReinstate, VendorEventTypes.VendorReinstated, storeId, aggregateVersion: 2),
            ct);
        Assert.False(summary.IsActive);

        // Fresh reinstate v5 activates StoreSummary again.
        timeProvider.Advance(TimeSpan.FromMinutes(5));
        VendorReinstatedIntegrationEvent freshReinstate = new(Guid.CreateVersion7(), timeProvider.GetUtcNow(), storeId);
        await reinstateHandler.HandleAsync(
            CreateContext(freshReinstate, VendorEventTypes.VendorReinstated, storeId, aggregateVersion: 5),
            ct);

        Assert.True(summary.IsActive);
        Assert.Equal(5, summary.SourceAggregateVersion);
        Assert.Empty(summary.DomainEvents);
    }

    [Fact]
    public async Task StoreCopiesUseCases_RefreshAndGetStoreSummaryWorkWithStaleGuard()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        FakeTimeProvider timeProvider = new(FixedNow);
        InMemoryStoreSummaryRepository storeSummaries = new();

        RefreshStoreSummaryCommandHandler refreshHandler = new(
            storeSummaries,
            timeProvider,
            NullLogger<RefreshStoreSummaryCommandHandler>.Instance);
        GetStoreSummaryQueryHandler getHandler = new(storeSummaries);

        Guid storeId = Guid.CreateVersion7();

        Result<GetStoreSummaryResponse> missing = await getHandler.HandleAsync(new GetStoreSummaryQuery(storeId), ct);
        Assert.True(missing.IsFailure);
        Assert.Equal(ErrorType.NotFound, missing.Error.Type);

        Result<StoreSummaryDto> first = await refreshHandler.HandleAsync(
            new RefreshStoreSummaryCommand(storeId, "Nile Market", "سوق النيل", IsActive: true, SourceAggregateVersion: 3),
            ct);
        Assert.True(first.IsSuccess);
        Assert.Equal("Nile Market", first.Value.Name);

        Result<GetStoreSummaryResponse> found = await getHandler.HandleAsync(new GetStoreSummaryQuery(storeId), ct);
        Assert.True(found.IsSuccess);
        Assert.Equal("Nile Market", found.Value.Store.Name);
        Assert.Equal("سوق النيل", found.Value.Store.NameAr);
        Assert.True(found.Value.Store.IsActive);
    }

    [Fact]
    public void CatalogConsumers_RegistersAllFourVendorHandlersQueueAndEventTypes()
    {
        ServiceCollection services = new();
        services.AddCatalogConsumers();

        IntegrationEventTypeRegistry registry = new();
        registry.RegisterCatalogConsumedEvents();

        Assert.Contains(services, d => d.ServiceType == typeof(IIntegrationEventHandler<VendorApprovedIntegrationEvent>) && d.ImplementationType == typeof(OnVendorApprovedHandler));
        Assert.Contains(services, d => d.ServiceType == typeof(IIntegrationEventHandler<VendorProfileChangedIntegrationEvent>) && d.ImplementationType == typeof(OnVendorProfileChangedHandler));
        Assert.Contains(services, d => d.ServiceType == typeof(IIntegrationEventHandler<VendorSuspendedIntegrationEvent>) && d.ImplementationType == typeof(OnVendorSuspendedHandler));
        Assert.Contains(services, d => d.ServiceType == typeof(IIntegrationEventHandler<VendorReinstatedIntegrationEvent>) && d.ImplementationType == typeof(OnVendorReinstatedHandler));

        ConsumerQueueRegistration queue = services
            .Select(d => d.ImplementationInstance)
            .OfType<ConsumerQueueRegistration>()
            .Single(q => q.QueueName == CatalogConsumers.VendorsQueueName);

        Assert.Equal(CatalogConsumers.VendorsQueueName, queue.QueueName);
        Assert.Equal("catalog", queue.ConsumerModule);
        Assert.Equal("catalog", queue.Schema);
        Assert.Equal("vendors", queue.PublisherModule);
        Assert.Contains(VendorEventTypes.VendorApproved, queue.RoutingKeys);
        Assert.Contains(VendorEventTypes.VendorProfileChanged, queue.RoutingKeys);
        Assert.Contains(VendorEventTypes.VendorSuspended, queue.RoutingKeys);
        Assert.Contains(VendorEventTypes.VendorReinstated, queue.RoutingKeys);

        Assert.True(registry.TryResolve(VendorEventTypes.VendorApproved, 1, out Type? approvedType));
        Assert.Equal(typeof(VendorApprovedIntegrationEvent), approvedType);
        Assert.True(registry.TryResolve(VendorEventTypes.VendorProfileChanged, 1, out Type? profileType));
        Assert.Equal(typeof(VendorProfileChangedIntegrationEvent), profileType);
        Assert.True(registry.TryResolve(VendorEventTypes.VendorSuspended, 1, out Type? suspendedType));
        Assert.Equal(typeof(VendorSuspendedIntegrationEvent), suspendedType);
        Assert.True(registry.TryResolve(VendorEventTypes.VendorReinstated, 1, out Type? reinstatedType));
        Assert.Equal(typeof(VendorReinstatedIntegrationEvent), reinstatedType);
    }

    private static ConsumeContext<TEvent> CreateContext<TEvent>(
        TEvent message,
        string eventType,
        Guid storeId,
        long aggregateVersion)
        where TEvent : class =>
        new(
            message,
            Guid.CreateVersion7(),
            eventType,
            Version: 1,
            FixedNow,
            storeId.ToString("D"),
            aggregateVersion,
            CorrelationId: Guid.CreateVersion7().ToString("D"),
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private static Category CreateElectronicsCategory(TimeProvider timeProvider)
    {
        LocalizedText name = LocalizedText.Create("إلكترونيات", "Electronics").Value;
        Category category = Category.Create(name, "electronics", parentId: null, AttributeTemplate.Empty, timeProvider).Value;
        category.ClearDomainEvents();
        return category;
    }

    private static Product CreateProduct(
        Guid storeId,
        Category category,
        string slug,
        string sku,
        ProductStatus targetStatus,
        Guid reviewerId,
        TimeProvider timeProvider)
    {
        LocalizedText title = LocalizedText.Create("هاتف ذكي", "Smart Phone").Value;
        Product product = Product.CreateDraft(storeId, category.Id, title, slug, timeProvider).Value;
        product.AddVariant(sku, LocalizedText.Create("أسود", "Black").Value, attributes: null, timeProvider);

        if (targetStatus == ProductStatus.Published)
        {
            Assert.True(product.Submit(category, timeProvider).IsSuccess);
            Assert.True(product.Approve(reviewerId, timeProvider).IsSuccess);
        }

        product.ClearDomainEvents();
        return product;
    }
}

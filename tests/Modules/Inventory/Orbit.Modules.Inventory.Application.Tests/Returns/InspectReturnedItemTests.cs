using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Fulfillment.Contracts.IntegrationEvents;
using Orbit.Modules.Inventory.Application.Abstractions;
using Orbit.Modules.Inventory.Application.IntegrationEventHandlers;
using Orbit.Modules.Inventory.Application.Returns.GetDamagedStock;
using Orbit.Modules.Inventory.Application.Returns.InspectReturnedItem;
using Orbit.Modules.Inventory.Contracts.Dtos;
using Orbit.Modules.Inventory.Domain.Returns;
using Orbit.Modules.Inventory.Domain.Returns.Events;
using Orbit.Modules.Inventory.Domain.StockItems;

using Xunit;

namespace Orbit.Modules.Inventory.Application.Tests.Returns;

public sealed class InspectReturnedItemTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 6, 2, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeReturnInspectionRepository _inspectionRepo = new();
    private readonly FakeStockItemRepository _stockRepo = new();
    private readonly FakeDamagedStockReadRepository _damagedReadRepo = new();
    private readonly FakeVendorsApi _vendorsApi = new();

    [Fact]
    public async Task OnReturnReceivedRecordsPendingInspectionAndIsIdempotent()
    {
        Guid shipmentId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid storeId = Guid.CreateVersion7();
        DateTimeOffset receivedAt = _clock.GetUtcNow();

        OnReturnReceivedHandler handler = new(
            _inspectionRepo,
            _clock,
            NullLogger<OnReturnReceivedHandler>.Instance);

        ReturnReceivedIntegrationEvent ev = new(
            Guid.CreateVersion7(),
            receivedAt,
            shipmentId,
            subOrderId,
            storeId,
            receivedAt);

        await handler.HandleAsync(CreateContext(ev), CancellationToken.None);
        await handler.HandleAsync(CreateContext(ev), CancellationToken.None);

        InspectionResult saved = Assert.Single(_inspectionRepo.Inspections);
        Assert.Equal(shipmentId, saved.ShipmentId);
        Assert.Equal(subOrderId, saved.SubOrderId);
        Assert.Equal(storeId, saved.StoreId);
        Assert.Equal(InspectionStatus.Pending, saved.Status);
    }

    [Fact]
    public async Task OnReturnReceivedRejectsEmptyIdsAsNonRetryable()
    {
        OnReturnReceivedHandler handler = new(
            _inspectionRepo,
            _clock,
            NullLogger<OnReturnReceivedHandler>.Instance);

        ReturnReceivedIntegrationEvent badEvent = new(
            Guid.CreateVersion7(),
            _clock.GetUtcNow(),
            Guid.Empty,
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            _clock.GetUtcNow());

        await Assert.ThrowsAsync<NonRetryableIntegrationEventException>(
            () => handler.HandleAsync(CreateContext(badEvent), CancellationToken.None));
    }

    [Fact]
    public async Task GivenReturnReceivedWhenInspectedAsGoodThenReturnsUnitToSellableStockAndRaisesItemRestocked()
    {
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid actorUserId = Guid.CreateVersion7();
        _vendorsApi.Memberships.Add((storeId, actorUserId));

        StockItem stockItem = CreateStockItem(storeId, initialOnHand: 5);
        _stockRepo.Add(stockItem);
        await SeedReturnReceivedAsync(subOrderId, storeId);

        InspectReturnedItemCommandHandler handler = CreateInspectHandler();
        Result<InspectionResultDto> result = await handler.HandleAsync(
            new InspectReturnedItemCommand(
                subOrderId,
                stockItem.Id.Value,
                Quantity: 2,
                Condition: "Good",
                Notes: "Sealed box",
                actorUserId,
                IsAdmin: false),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("Restocked", result.Value.Status);
        Assert.Equal("Good", result.Value.Condition);
        Assert.Equal(2, result.Value.Quantity);

        Assert.Equal(7, stockItem.OnHand.Value);
        Assert.Equal(7, stockItem.Available.Value);
        Assert.Contains(stockItem.Adjustments, a => a.Reason == AdjustmentReason.ReturnedGood && a.Delta == 2);

        Assert.Empty(_inspectionRepo.DamagedEntries);
        InspectionResult inspection = Assert.Single(_inspectionRepo.Inspections);
        ItemRestockedDomainEvent restockedEvent = Assert.Single(
            inspection.DomainEvents.OfType<ItemRestockedDomainEvent>());
        Assert.Equal(7, restockedEvent.OnHandAfter);
        Assert.Equal(7, restockedEvent.AvailableAfter);
    }

    [Fact]
    public async Task GivenReturnReceivedWhenInspectedAsDamagedThenMovesToDamagedBucketAndNeverBecomesSellable()
    {
        Guid storeId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid actorUserId = Guid.CreateVersion7();
        _vendorsApi.Memberships.Add((storeId, actorUserId));

        StockItem stockItem = CreateStockItem(storeId, initialOnHand: 5);
        _stockRepo.Add(stockItem);
        await SeedReturnReceivedAsync(subOrderId, storeId);

        InspectReturnedItemCommandHandler handler = CreateInspectHandler();
        Result<InspectionResultDto> result = await handler.HandleAsync(
            new InspectReturnedItemCommand(
                subOrderId,
                stockItem.Id.Value,
                Quantity: 2,
                Condition: "Damaged",
                Notes: "Broken seal and scratched",
                actorUserId,
                IsAdmin: false),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("MarkedDamaged", result.Value.Status);
        Assert.Equal("Damaged", result.Value.Condition);

        // Sellable stock must remain completely unchanged.
        Assert.Equal(5, stockItem.OnHand.Value);
        Assert.Equal(5, stockItem.Available.Value);
        Assert.DoesNotContain(stockItem.Adjustments, a => a.Reason == AdjustmentReason.ReturnedGood);

        // Damaged unit is recorded in the immutable damaged bucket.
        DamagedStockEntry damagedEntry = Assert.Single(_inspectionRepo.DamagedEntries);
        Assert.Equal(stockItem.Id, damagedEntry.StockItemId);
        Assert.Equal(2, damagedEntry.Quantity.Value);
        Assert.Equal("Broken seal and scratched", damagedEntry.Notes);

        InspectionResult inspection = Assert.Single(_inspectionRepo.Inspections);
        ItemMarkedDamagedDomainEvent damagedEvent = Assert.Single(
            inspection.DomainEvents.OfType<ItemMarkedDamagedDomainEvent>());
        Assert.Equal(damagedEntry.Id, damagedEvent.DamagedStockEntryId);
        Assert.Equal(2, damagedEvent.Quantity);

        // Attempting to re-inspect as Good to make it sellable is rejected.
        Result<InspectionResultDto> secondAttempt = await handler.HandleAsync(
            new InspectReturnedItemCommand(
                subOrderId,
                stockItem.Id.Value,
                Quantity: 2,
                Condition: "Good",
                Notes: null,
                actorUserId,
                IsAdmin: false),
            CancellationToken.None);

        Assert.True(secondAttempt.IsFailure);
        Assert.Equal(ReturnErrors.AlreadyInspected.Code, secondAttempt.Error.Code);
        Assert.Equal(5, stockItem.OnHand.Value);
    }

    [Fact]
    public async Task InspectReturnedItemRejectsMissingReturnUnauthorizedActorAndCrossStoreStockItem()
    {
        Guid storeId = Guid.CreateVersion7();
        Guid otherStoreId = Guid.CreateVersion7();
        Guid subOrderId = Guid.CreateVersion7();
        Guid memberUserId = Guid.CreateVersion7();
        Guid outsiderUserId = Guid.CreateVersion7();
        _vendorsApi.Memberships.Add((storeId, memberUserId));

        StockItem otherStoreStock = CreateStockItem(otherStoreId, initialOnHand: 3);
        _stockRepo.Add(otherStoreStock);

        InspectReturnedItemCommandHandler handler = CreateInspectHandler();

        // Not received yet -> 404.
        Result<InspectionResultDto> notFound = await handler.HandleAsync(
            new InspectReturnedItemCommand(subOrderId, otherStoreStock.Id.Value, 1, "Good", null, memberUserId, false),
            CancellationToken.None);
        Assert.Equal(ReturnErrors.ReturnNotReceived.Code, notFound.Error.Code);

        await SeedReturnReceivedAsync(subOrderId, storeId);

        // Unauthorized outsider -> 403.
        Result<InspectionResultDto> forbidden = await handler.HandleAsync(
            new InspectReturnedItemCommand(subOrderId, otherStoreStock.Id.Value, 1, "Good", null, outsiderUserId, false),
            CancellationToken.None);
        Assert.Equal(InventoryUseCaseErrors.UnauthorizedStoreAction.Code, forbidden.Error.Code);

        // Cross-store stock item -> 403.
        Result<InspectionResultDto> crossStore = await handler.HandleAsync(
            new InspectReturnedItemCommand(subOrderId, otherStoreStock.Id.Value, 1, "Good", null, memberUserId, false),
            CancellationToken.None);
        Assert.Equal(ReturnErrors.StockItemStoreMismatch.Code, crossStore.Error.Code);
    }

    [Fact]
    public async Task GetDamagedStockReturnsStoreBucketAndRejectsUnauthorizedCaller()
    {
        Guid storeId = Guid.CreateVersion7();
        Guid memberUserId = Guid.CreateVersion7();
        Guid outsiderUserId = Guid.CreateVersion7();
        _vendorsApi.Memberships.Add((storeId, memberUserId));

        _damagedReadRepo.Items.Add(new DamagedStockItemDto(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            storeId,
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Quantity: 1,
            Notes: "Crushed box",
            memberUserId,
            _clock.GetUtcNow()));

        GetDamagedStockQueryHandler handler = new(_damagedReadRepo, _vendorsApi);

        Result<GetDamagedStockResponse> denied = await handler.HandleAsync(
            new GetDamagedStockQuery(storeId, outsiderUserId, IsAdmin: false),
            CancellationToken.None);
        Assert.True(denied.IsFailure);
        Assert.Equal(InventoryUseCaseErrors.UnauthorizedStoreAction.Code, denied.Error.Code);

        Result<GetDamagedStockResponse> ok = await handler.HandleAsync(
            new GetDamagedStockQuery(storeId, memberUserId, IsAdmin: false),
            CancellationToken.None);
        Assert.True(ok.IsSuccess);
        Assert.Single(ok.Value.Items);
    }

    private async Task SeedReturnReceivedAsync(Guid subOrderId, Guid storeId)
    {
        OnReturnReceivedHandler receiver = new(
            _inspectionRepo,
            _clock,
            NullLogger<OnReturnReceivedHandler>.Instance);

        ReturnReceivedIntegrationEvent ev = new(
            Guid.CreateVersion7(),
            _clock.GetUtcNow(),
            Guid.CreateVersion7(),
            subOrderId,
            storeId,
            _clock.GetUtcNow());

        await receiver.HandleAsync(CreateContext(ev), CancellationToken.None);
    }

    private InspectReturnedItemCommandHandler CreateInspectHandler() =>
        new(
            _inspectionRepo,
            _stockRepo,
            _vendorsApi,
            _clock,
            NullLogger<InspectReturnedItemCommandHandler>.Instance);

    private StockItem CreateStockItem(Guid storeId, int initialOnHand) =>
        StockItem.Create(
            storeId,
            SkuId.From(Guid.CreateVersion7()),
            WarehouseId.New(_clock),
            "SKU-RET-1",
            Quantity.Create(initialOnHand).Value,
            lowStockThreshold: 2,
            _clock).Value;

    private static ConsumeContext<ReturnReceivedIntegrationEvent> CreateContext(ReturnReceivedIntegrationEvent ev) =>
        new(
            Message: ev,
            EventId: ev.EventId,
            EventType: FulfillmentEventTypes.ReturnReceived,
            Version: 1,
            OccurredAt: ev.OccurredAt,
            AggregateId: ev.ShipmentId.ToString("D"),
            AggregateVersion: 1,
            CorrelationId: null,
            CausationId: null,
            TraceParent: null,
            Attempt: 1,
            RetryCount: 0);

    private sealed class FakeReturnInspectionRepository : IReturnInspectionRepository
    {
        public List<InspectionResult> Inspections { get; } = [];

        public List<DamagedStockEntry> DamagedEntries { get; } = [];

        public Task<InspectionResult?> GetBySubOrderIdAsync(Guid subOrderId, CancellationToken cancellationToken) =>
            Task.FromResult(Inspections.FirstOrDefault(x => x.SubOrderId == subOrderId));

        public Task<bool> ExistsForShipmentAsync(Guid shipmentId, CancellationToken cancellationToken) =>
            Task.FromResult(Inspections.Any(x => x.ShipmentId == shipmentId));

        public void Add(InspectionResult inspection) => Inspections.Add(inspection);

        public void AddDamagedStock(DamagedStockEntry entry) => DamagedEntries.Add(entry);
    }

    private sealed class FakeDamagedStockReadRepository : IDamagedStockReadRepository
    {
        public List<DamagedStockItemDto> Items { get; } = [];

        public Task<IReadOnlyList<DamagedStockItemDto>> ListByStoreAsync(
            Guid storeId,
            int limit,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DamagedStockItemDto>>([.. Items.Where(x => x.StoreId == storeId).Take(limit)]);
    }
}

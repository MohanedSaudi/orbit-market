using Microsoft.Extensions.Logging.Abstractions;

using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Pricing.Application.Abstractions;
using Orbit.Modules.Pricing.Application.PriceLists.DomainEventHandlers;
using Orbit.Modules.Pricing.Application.PriceLists.SetPrice;
using Orbit.Modules.Pricing.Contracts.Dtos;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Domain.PriceLists;
using Orbit.Modules.Pricing.Domain.PriceLists.Events;

namespace Orbit.Modules.Pricing.Application.Tests.PriceLists;

public sealed class SetPriceCommandHandlerTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 1, 11, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task HandleAsync_AuthorizedStoreMemberSetsEgpPrice_UpdatesEntryAndEnqueuesIntegrationEvent()
    {
        FakeTimeProvider clock = new(BaseTime);
        InMemoryPriceListRepository repository = new();
        StubVendorsApi vendorsApi = new();
        RecordingPricingOutbox outbox = new();

        Guid storeId = Guid.CreateVersion7(BaseTime);
        Guid vendorUserId = Guid.CreateVersion7(BaseTime);
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));
        vendorsApi.AddMember(storeId, vendorUserId);

        PriceList list = PriceList.CreateDefault(storeId, Money.FromMinorUnits(5000, Currency.Egp).Value, clock).Value;
        list.EnsureDefaultEntry(skuId, Guid.CreateVersion7(BaseTime), "SKU-100", 0.14m, clock);
        repository.Add(list);

        SetPriceCommandHandler handler = new(
            repository,
            vendorsApi,
            clock,
            NullLogger<SetPriceCommandHandler>.Instance);

        SetPriceCommand command = new(
            SkuId: skuId.Value,
            ActorUserId: vendorUserId,
            IsAdmin: false,
            UnitPriceMinorUnits: 11400,
            CurrencyCode: "EGP",
            EffectiveFrom: null,
            EffectiveTo: null);

        Result<SkuPriceDto> result = await handler.HandleAsync(command, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(11400, result.Value.UnitPriceMinorUnits);
        Assert.Equal("EGP", result.Value.CurrencyCode);
        Assert.True(result.Value.IsPriced);

        PriceChangedDomainEvent domainEvent = Assert.Single(list.DomainEvents.OfType<PriceChangedDomainEvent>());
        PriceChangedDomainEventHandler eventHandler = new(outbox);
        await eventHandler.HandleAsync(
            new DomainEventNotification<PriceChangedDomainEvent>(domainEvent),
            TestContext.Current.CancellationToken);

        EnqueuedOutboxMessage outboxMessage = Assert.Single(outbox.Messages);
        Assert.Equal(PricingEventTypes.PriceChanged, outboxMessage.EventType);
        PriceChangedIntegrationEvent integrationEvent = Assert.IsType<PriceChangedIntegrationEvent>(outboxMessage.Payload);
        Assert.Equal(skuId.Value, integrationEvent.SkuId);
        Assert.Equal(11400, integrationEvent.NewUnitPriceMinorUnits);
    }

    [Fact]
    public async Task HandleAsync_UnauthorizedUser_ReturnsForbidden()
    {
        FakeTimeProvider clock = new(BaseTime);
        InMemoryPriceListRepository repository = new();
        StubVendorsApi vendorsApi = new();

        Guid storeId = Guid.CreateVersion7(BaseTime);
        SkuId skuId = SkuId.From(Guid.CreateVersion7(BaseTime));
        PriceList list = PriceList.CreateDefault(storeId, Money.FromMinorUnits(5000, Currency.Egp).Value, clock).Value;
        list.EnsureDefaultEntry(skuId, Guid.CreateVersion7(BaseTime), "SKU-200", 0.14m, clock);
        repository.Add(list);

        SetPriceCommandHandler handler = new(
            repository,
            vendorsApi,
            clock,
            NullLogger<SetPriceCommandHandler>.Instance);

        Result<SkuPriceDto> result = await handler.HandleAsync(
            new SetPriceCommand(skuId.Value, Guid.CreateVersion7(BaseTime), false, 11400, "EGP", null, null),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Forbidden, result.Error.Type);
        Assert.Equal(PriceErrors.UnauthorizedStoreAction.Code, result.Error.Code);
    }
}

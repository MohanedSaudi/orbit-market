using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Pricing.Contracts.IntegrationEvents;
using Orbit.Modules.Pricing.Domain.PriceLists.Events;

namespace Orbit.Modules.Pricing.Infrastructure.Messaging;

internal sealed class PricingOutboxEventMapper : IOutboxEventMapper
{
    public OutboxEventDescriptor? Map(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        return domainEvent switch
        {
            PriceChangedDomainEvent e => OutboxEventDescriptor.Create(
                PricingEventTypes.PriceChanged,
                new PriceChangedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.PriceListId.Value,
                    e.PriceEntryId.Value,
                    e.StoreId,
                    e.SkuId.Value,
                    e.PreviousUnitPrice?.MinorUnits,
                    e.NewUnitPrice.MinorUnits,
                    e.NewUnitPrice.Currency.Code),
                e.Version),

            _ => null,
        };
    }
}

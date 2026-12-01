using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Catalog.Contracts.IntegrationEvents;
using Orbit.Modules.Catalog.Domain.Categories.Events;
using Orbit.Modules.Catalog.Domain.Products.Events;
using Orbit.Modules.Catalog.Domain.StoreCopies.Events;

namespace Orbit.Modules.Catalog.Infrastructure.Messaging;

internal sealed class CatalogOutboxEventMapper : IOutboxEventMapper
{
    public OutboxEventDescriptor? Map(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        return domainEvent switch
        {
            ProductSubmittedDomainEvent e => OutboxEventDescriptor.Create(
                CatalogEventTypes.ProductSubmitted,
                new ProductSubmittedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ProductId.Value,
                    e.StoreId,
                    e.CategoryId.Value,
                    e.Title.Ar,
                    e.Title.En),
                e.Version),

            ProductRejectedDomainEvent e => OutboxEventDescriptor.Create(
                CatalogEventTypes.ProductRejected,
                new ProductRejectedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ProductId.Value,
                    e.StoreId,
                    e.ReviewerUserId,
                    e.Reason),
                e.Version),

            ProductPublishedDomainEvent e => OutboxEventDescriptor.Create(
                CatalogEventTypes.ProductPublished,
                new ProductPublishedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ProductId.Value,
                    e.StoreId,
                    e.CategoryId.Value,
                    e.Title.Ar,
                    e.Title.En,
                    [.. e.Variants.Select(static v => new PublishedVariantItem(
                        v.VariantId.Value,
                        v.Sku,
                        v.Title.Ar,
                        v.Title.En))]),
                e.Version),

            ProductUnpublishedDomainEvent e => OutboxEventDescriptor.Create(
                CatalogEventTypes.ProductUnpublished,
                new ProductUnpublishedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ProductId.Value,
                    e.StoreId,
                    e.Reason,
                    [.. e.VariantIds.Select(static id => id.Value)]),
                e.Version),

            ProductChangedDomainEvent e => OutboxEventDescriptor.Create(
                CatalogEventTypes.ProductChanged,
                new ProductChangedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ProductId.Value,
                    e.StoreId,
                    e.CategoryId.Value,
                    e.Title.Ar,
                    e.Title.En,
                    e.Slug),
                e.Version),

            CategoryCreatedDomainEvent => null,
            StoreSummaryRefreshedDomainEvent => null,
            _ => null,
        };
    }
}

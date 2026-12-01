using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Categories;
using Orbit.Modules.Catalog.Application.StoreCopies;
using Orbit.Modules.Catalog.Domain.StoreCopies;
using Orbit.Modules.Vendors.Contracts;
using Orbit.Modules.Vendors.Contracts.Dtos;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Catalog.Application.IntegrationEventHandlers;

/// <summary>
/// Marks <see cref="StoreSummary"/> active again when a suspended vendor is reinstated.
/// Does not auto-republish previously unpublished listings.
/// </summary>
internal sealed class OnVendorReinstatedHandler(
    IStoreSummaryRepository storeSummaryRepository,
    IVendorsApi vendorsApi,
    TimeProvider timeProvider,
    ILogger<OnVendorReinstatedHandler> logger) : IIntegrationEventHandler<VendorReinstatedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<VendorReinstatedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        VendorReinstatedIntegrationEvent message = context.Message;
        using Activity? activity = CategoryTelemetry.ActivitySource.StartActivity("catalog.on_vendor_reinstated");
        activity?.SetTag("orbit.catalog.event_id", context.EventId);
        activity?.SetTag("orbit.catalog.store_id", message.StoreId);
        activity?.SetTag("orbit.catalog.aggregate_version", context.AggregateVersion);

        if (message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("VendorReinstated event contained an empty StoreId.");
        }

        long incomingVersion = Math.Max(0, context.AggregateVersion);
        StoreSummaryId storeId = StoreSummaryId.From(message.StoreId);
        StoreSummary? existing = await storeSummaryRepository
            .GetByIdAsync(storeId, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            StoreDto? store = await vendorsApi
                .GetStoreAsync(message.StoreId, cancellationToken)
                .ConfigureAwait(false);
            if (store is null)
            {
                RecordOutcome("store_missing", context.EventId, message.StoreId);
                return;
            }

            Result<StoreSummary> created = StoreSummary.Create(
                storeId,
                store.Name,
                store.NameAr,
                isActive: true,
                incomingVersion,
                timeProvider);
            if (created.IsFailure)
            {
                throw new NonRetryableIntegrationEventException(
                    $"Cannot create reinstated StoreSummary for store '{message.StoreId}': {created.Error.Code}.");
            }

            created.Value.ClearDomainEvents();
            await storeSummaryRepository.AddAsync(created.Value, cancellationToken).ConfigureAwait(false);
            RecordOutcome("created_active", context.EventId, message.StoreId);
            return;
        }

        if (incomingVersion > 0 && existing.SourceAggregateVersion > 0 && incomingVersion < existing.SourceAggregateVersion)
        {
            StoreSummaryTelemetry.VendorConsumerEvents.Add(
                1,
                new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorReinstated),
                new KeyValuePair<string, object?>("outcome", "ignored_stale"));
            StoreSummaryTelemetry.StaleVendorEventIgnored(
                logger,
                VendorEventTypes.VendorReinstated,
                context.EventId,
                message.StoreId,
                incomingVersion,
                existing.SourceAggregateVersion);
            return;
        }

        Result refreshResult = existing.Refresh(
            existing.Name,
            existing.NameAr,
            isActive: true,
            incomingVersion,
            timeProvider);
        if (refreshResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Cannot reinstate StoreSummary for store '{message.StoreId}': {refreshResult.Error.Code}.");
        }

        existing.ClearDomainEvents();
        RecordOutcome("reinstated", context.EventId, message.StoreId);
    }

    private void RecordOutcome(string outcome, Guid eventId, Guid storeId)
    {
        StoreSummaryTelemetry.VendorConsumerEvents.Add(
            1,
            new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorReinstated),
            new KeyValuePair<string, object?>("outcome", outcome));
        StoreSummaryTelemetry.VendorEventProcessed(
            logger,
            VendorEventTypes.VendorReinstated,
            eventId,
            storeId,
            outcome);
    }
}

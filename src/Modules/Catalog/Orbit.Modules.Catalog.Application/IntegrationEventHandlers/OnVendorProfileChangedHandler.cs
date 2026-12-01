using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Catalog.Application.Categories;
using Orbit.Modules.Catalog.Application.StoreCopies;
using Orbit.Modules.Catalog.Domain.StoreCopies;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Catalog.Application.IntegrationEventHandlers;

/// <summary>
/// Upserts store display names on <see cref="StoreSummary"/> when a vendor profile changes,
/// safely ignoring out-of-order deliveries with a lower <see cref="ConsumeContext{TEvent}.AggregateVersion"/>.
/// </summary>
internal sealed class OnVendorProfileChangedHandler(
    IStoreSummaryRepository storeSummaryRepository,
    TimeProvider timeProvider,
    ILogger<OnVendorProfileChangedHandler> logger) : IIntegrationEventHandler<VendorProfileChangedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<VendorProfileChangedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        VendorProfileChangedIntegrationEvent message = context.Message;
        using Activity? activity = CategoryTelemetry.ActivitySource.StartActivity("catalog.on_vendor_profile_changed");
        activity?.SetTag("orbit.catalog.event_id", context.EventId);
        activity?.SetTag("orbit.catalog.store_id", message.StoreId);
        activity?.SetTag("orbit.catalog.aggregate_version", context.AggregateVersion);

        if (message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("VendorProfileChanged event contained an empty StoreId.");
        }

        long incomingVersion = Math.Max(0, context.AggregateVersion);
        StoreSummaryId storeId = StoreSummaryId.From(message.StoreId);
        StoreSummary? existing = await storeSummaryRepository
            .GetByIdAsync(storeId, cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            Result<StoreSummary> created = StoreSummary.Create(
                storeId,
                message.Name,
                message.NameAr,
                isActive: true,
                incomingVersion,
                timeProvider);

            if (created.IsFailure)
            {
                throw new NonRetryableIntegrationEventException(
                    $"Cannot create StoreSummary for store '{message.StoreId}': {created.Error.Code} ({created.Error.Description}).");
            }

            created.Value.ClearDomainEvents();
            await storeSummaryRepository.AddAsync(created.Value, cancellationToken).ConfigureAwait(false);
            RecordOutcome("created", context.EventId, message.StoreId);
            return;
        }

        if (incomingVersion > 0 && existing.SourceAggregateVersion > 0 && incomingVersion < existing.SourceAggregateVersion)
        {
            StoreSummaryTelemetry.VendorConsumerEvents.Add(
                1,
                new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorProfileChanged),
                new KeyValuePair<string, object?>("outcome", "ignored_stale"));
            StoreSummaryTelemetry.StaleVendorEventIgnored(
                logger,
                VendorEventTypes.VendorProfileChanged,
                context.EventId,
                message.StoreId,
                incomingVersion,
                existing.SourceAggregateVersion);
            return;
        }

        Result refreshResult = existing.Refresh(
            message.Name,
            message.NameAr,
            existing.IsActive,
            incomingVersion,
            timeProvider);
        if (refreshResult.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Cannot update StoreSummary for store '{message.StoreId}': {refreshResult.Error.Code} ({refreshResult.Error.Description}).");
        }

        existing.ClearDomainEvents();
        RecordOutcome("updated", context.EventId, message.StoreId);
    }

    private void RecordOutcome(string outcome, Guid eventId, Guid storeId)
    {
        StoreSummaryTelemetry.VendorConsumerEvents.Add(
            1,
            new KeyValuePair<string, object?>("event_type", VendorEventTypes.VendorProfileChanged),
            new KeyValuePair<string, object?>("outcome", outcome));
        StoreSummaryTelemetry.VendorEventProcessed(
            logger,
            VendorEventTypes.VendorProfileChanged,
            eventId,
            storeId,
            outcome);
    }
}

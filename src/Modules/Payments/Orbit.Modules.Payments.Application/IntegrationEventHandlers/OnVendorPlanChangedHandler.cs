using System.Diagnostics;

using Microsoft.Extensions.Logging;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Domain;
using Orbit.Modules.Payments.Application.Abstractions;
using Orbit.Modules.Payments.Domain.Commission;
using Orbit.Modules.Vendors.Contracts.IntegrationEvents;

namespace Orbit.Modules.Payments.Application.IntegrationEventHandlers;

/// <summary>
/// Synchronizes Payments' local <see cref="VendorCommissionProfile"/> read copy when Vendors publishes
/// <see cref="VendorPlanChangedIntegrationEvent"/>. Affects new orders only; previously placed orders
/// retain their frozen <c>PriceSnapshot</c> rates.
/// </summary>
internal sealed class OnVendorPlanChangedHandler(
    IVendorCommissionProfileRepository profileRepository,
    TimeProvider timeProvider,
    ILogger<OnVendorPlanChangedHandler> logger) : IIntegrationEventHandler<VendorPlanChangedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<VendorPlanChangedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        VendorPlanChangedIntegrationEvent message = context.Message;
        using Activity? activity = PaymentsApplicationTelemetry.ActivitySource.StartActivity("payments.on_vendor_plan_changed");
        activity?.SetTag("orbit.payments.event_id", context.EventId);
        activity?.SetTag("orbit.payments.vendor_id", message.StoreId);
        activity?.SetTag("orbit.payments.aggregate_version", context.AggregateVersion);

        if (message.StoreId == Guid.Empty)
        {
            throw new NonRetryableIntegrationEventException("VendorPlanChanged event contained an empty StoreId.");
        }

        long incomingVersion = Math.Max(0, context.AggregateVersion);
        VendorCommissionProfile? profile = await profileRepository
            .GetByVendorIdAsync(message.StoreId, cancellationToken)
            .ConfigureAwait(false);

        bool isNew = profile is null;
        if (profile is null)
        {
            Result<VendorCommissionProfile> created = VendorCommissionProfile.CreateDefault(message.StoreId, timeProvider);
            if (created.IsFailure)
            {
                throw new NonRetryableIntegrationEventException(created.Error.Description);
            }

            profile = created.Value;
        }

        Result<bool> applied = profile.ApplyPlanChange(
            message.NewPlan,
            message.CommissionReductionRate,
            incomingVersion,
            timeProvider);
        if (applied.IsFailure)
        {
            throw new NonRetryableIntegrationEventException(
                $"Invalid VendorPlanChanged payload for Store '{message.StoreId}': {applied.Error.Code} ({applied.Error.Description}).");
        }

        if (isNew)
        {
            await profileRepository.AddAsync(profile, cancellationToken).ConfigureAwait(false);
        }

        if (!applied.Value)
        {
            PaymentsApplicationTelemetry.CommissionOperations.Add(
                1,
                new KeyValuePair<string, object?>("operation", "vendor_plan_changed"),
                new KeyValuePair<string, object?>("outcome", "ignored_stale"));
            PaymentsApplicationTelemetry.StaleVendorEventIgnored(
                logger,
                VendorEventTypes.VendorPlanChanged,
                context.EventId,
                message.StoreId,
                incomingVersion,
                profile.PlanSourceAggregateVersion);
            return;
        }

        PaymentsApplicationTelemetry.CommissionOperations.Add(
            1,
            new KeyValuePair<string, object?>("operation", "vendor_plan_changed"),
            new KeyValuePair<string, object?>("outcome", "updated"));
        PaymentsApplicationTelemetry.VendorCommissionProfileUpdated(
            logger,
            message.StoreId,
            "plan",
            profile.CurrentPlan,
            profile.PlanReductionRate,
            context.EventId);
    }
}

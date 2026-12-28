using System.Diagnostics;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ordering.Contracts.IntegrationEvents;
using Orbit.Modules.Reporting.Projections;

namespace Orbit.Modules.Reporting.Consumers;

internal sealed class OnCheckoutStartedHandler(FunnelProjection funnel)
    : IIntegrationEventHandler<CheckoutStartedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<CheckoutStartedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.checkout_started");
        activity?.SetTag("orbit.event_id", context.EventId);

        await funnel.ApplyCheckoutStartedAsync(
            context.Message.OccurredAt,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class OnOrderGroupPlacedHandler(FunnelProjection funnel, GmvProjection gmv)
    : IIntegrationEventHandler<OrderGroupPlacedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<OrderGroupPlacedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.order_group_placed");
        activity?.SetTag("orbit.event_id", context.EventId);

        OrderGroupPlacedIntegrationEvent msg = context.Message;
        await funnel.ApplyOrderGroupPlacedAsync(msg.OccurredAt, context.EventType, cancellationToken).ConfigureAwait(false);
        await gmv.ApplyOrderGroupPlacedAsync(
            msg.OccurredAt,
            msg.CurrencyCode,
            msg.GrandTotalMinorUnits,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class OnOrderCancelledHandler(DailyVendorSalesProjection vendorSales, FunnelProjection funnel)
    : IIntegrationEventHandler<OrderCancelledIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<OrderCancelledIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.order_cancelled");
        activity?.SetTag("orbit.event_id", context.EventId);

        OrderCancelledIntegrationEvent msg = context.Message;
        await vendorSales.ApplyOrderCancelledAsync(
            msg.OccurredAt,
            msg.StoreId,
            msg.CurrencyCode,
            msg.RefundableMinorUnits,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
        await funnel.ApplyOrderCancelledAsync(msg.OccurredAt, context.EventType, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class OnOrderCompletedHandler(DailyVendorSalesProjection vendorSales, FunnelProjection funnel)
    : IIntegrationEventHandler<OrderCompletedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<OrderCompletedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.order_completed");
        activity?.SetTag("orbit.event_id", context.EventId);

        OrderCompletedIntegrationEvent msg = context.Message;
        await vendorSales.ApplyOrderCompletedAsync(
            msg.OccurredAt,
            msg.StoreId,
            msg.CurrencyCode,
            msg.TotalMinorUnits,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
        await funnel.ApplyOrderCompletedAsync(msg.OccurredAt, context.EventType, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class OnLineCancelledHandler(DailyVendorSalesProjection vendorSales)
    : IIntegrationEventHandler<LineCancelledIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<LineCancelledIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.line_cancelled");
        activity?.SetTag("orbit.event_id", context.EventId);

        LineCancelledIntegrationEvent msg = context.Message;
        await vendorSales.ApplyLineCancelledAsync(
            msg.OccurredAt, msg.StoreId, msg.CurrencyCode, msg.LineNetMinorUnits, context.EventType, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class OnReturnCompletedHandler(DailyVendorSalesProjection vendorSales)
    : IIntegrationEventHandler<ReturnCompletedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<ReturnCompletedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.return_completed");
        activity?.SetTag("orbit.event_id", context.EventId);

        ReturnCompletedIntegrationEvent msg = context.Message;
        await vendorSales.ApplyReturnCompletedAsync(
            msg.OccurredAt, msg.StoreId, msg.CurrencyCode, msg.RefundMinorUnits, context.EventType, cancellationToken).ConfigureAwait(false);
    }
}

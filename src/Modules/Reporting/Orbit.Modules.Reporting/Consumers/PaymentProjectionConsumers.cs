using System.Diagnostics;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Payments.Contracts.IntegrationEvents;
using Orbit.Modules.Reporting.Projections;

namespace Orbit.Modules.Reporting.Consumers;

internal sealed class OnPaymentCapturedHandler(
    FunnelProjection funnel,
    GmvProjection gmv,
    TakeRateProjection takeRate)
    : IIntegrationEventHandler<PaymentCapturedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<PaymentCapturedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.payment_captured");
        activity?.SetTag("orbit.event_id", context.EventId);

        PaymentCapturedIntegrationEvent msg = context.Message;
        await funnel.ApplyPaymentCapturedAsync(msg.OccurredAt, context.EventType, cancellationToken).ConfigureAwait(false);
        await gmv.ApplyPaymentCapturedAsync(
            msg.OccurredAt,
            msg.CurrencyCode,
            msg.CapturedAmountMinorUnits,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
        await takeRate.ApplyPaymentCapturedAsync(
            msg.OccurredAt,
            msg.CurrencyCode,
            msg.CapturedAmountMinorUnits,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class OnRefundIssuedHandler(GmvProjection gmv, TakeRateProjection takeRate)
    : IIntegrationEventHandler<RefundIssuedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<RefundIssuedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.refund_issued");
        activity?.SetTag("orbit.event_id", context.EventId);

        RefundIssuedIntegrationEvent msg = context.Message;
        await gmv.ApplyRefundIssuedAsync(
            msg.OccurredAt,
            msg.CurrencyCode,
            msg.RefundAmountMinorUnits,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
        await takeRate.ApplyRefundIssuedAsync(
            msg.OccurredAt,
            msg.CurrencyCode,
            msg.RefundAmountMinorUnits,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class OnEscrowReleasedHandler(DailyVendorSalesProjection vendorSales, TakeRateProjection takeRate)
    : IIntegrationEventHandler<EscrowReleasedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<EscrowReleasedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.escrow_released");
        activity?.SetTag("orbit.event_id", context.EventId);

        EscrowReleasedIntegrationEvent msg = context.Message;
        await vendorSales.ApplyEscrowReleasedAsync(
            msg.OccurredAt,
            msg.VendorId,
            msg.CurrencyCode,
            msg.AmountMinorUnits,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
        await takeRate.ApplyEscrowReleasedAsync(
            msg.OccurredAt,
            msg.CurrencyCode,
            msg.AmountMinorUnits,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class OnCommissionChargedHandler(DailyVendorSalesProjection vendorSales, TakeRateProjection takeRate)
    : IIntegrationEventHandler<CommissionChargedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<CommissionChargedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.commission_charged");
        activity?.SetTag("orbit.event_id", context.EventId);

        CommissionChargedIntegrationEvent msg = context.Message;
        await vendorSales.ApplyCommissionChargedAsync(
            msg.OccurredAt,
            msg.VendorId,
            msg.CurrencyCode,
            msg.CommissionMinorUnits,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
        await takeRate.ApplyCommissionChargedAsync(
            msg.OccurredAt,
            msg.CurrencyCode,
            msg.CommissionMinorUnits,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
    }
}

using System.Diagnostics;

using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Reporting.Projections;

namespace Orbit.Modules.Reporting.Consumers;

internal sealed class OnAdClickChargedHandler(DailyAdCampaignMetricsProjection projection)
    : IIntegrationEventHandler<AdClickChargedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<AdClickChargedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.ad_click_charged");
        activity?.SetTag("orbit.event_id", context.EventId);

        AdClickChargedIntegrationEvent msg = context.Message;
        await projection.ApplyAdClickChargedAsync(
            msg.OccurredAt,
            msg.StoreId,
            msg.CampaignId,
            msg.CurrencyCode,
            msg.ChargedAmountMinorUnits,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class OnInvalidClickDiscardedHandler(DailyAdCampaignMetricsProjection projection)
    : IIntegrationEventHandler<InvalidClickDiscardedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<InvalidClickDiscardedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.invalid_click_discarded");
        activity?.SetTag("orbit.event_id", context.EventId);

        InvalidClickDiscardedIntegrationEvent msg = context.Message;
        await projection.ApplyInvalidClickDiscardedAsync(
            msg.OccurredAt,
            msg.StoreId,
            msg.CampaignId,
            msg.Reason,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class OnCampaignActivatedHandler(DailyAdCampaignMetricsProjection projection)
    : IIntegrationEventHandler<CampaignActivatedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<CampaignActivatedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.campaign_activated");
        activity?.SetTag("orbit.event_id", context.EventId);

        CampaignActivatedIntegrationEvent msg = context.Message;
        await projection.ApplyCampaignActivatedAsync(
            msg.OccurredAt,
            msg.StoreId,
            msg.CampaignId,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class OnCampaignPausedHandler(DailyAdCampaignMetricsProjection projection)
    : IIntegrationEventHandler<CampaignPausedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<CampaignPausedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.campaign_paused");
        activity?.SetTag("orbit.event_id", context.EventId);

        CampaignPausedIntegrationEvent msg = context.Message;
        await projection.ApplyCampaignPausedAsync(
            msg.OccurredAt,
            msg.StoreId,
            msg.CampaignId,
            msg.Reason,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class OnCampaignBudgetExhaustedHandler(DailyAdCampaignMetricsProjection projection)
    : IIntegrationEventHandler<CampaignBudgetExhaustedIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<CampaignBudgetExhaustedIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.campaign_budget_exhausted");
        activity?.SetTag("orbit.event_id", context.EventId);

        CampaignBudgetExhaustedIntegrationEvent msg = context.Message;
        await projection.ApplyCampaignBudgetExhaustedAsync(
            msg.OccurredAt,
            msg.StoreId,
            msg.CampaignId,
            msg.CurrencyCode,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class OnPlacementExpiredHandler(DailyAdPlacementExpiryProjection projection)
    : IIntegrationEventHandler<PlacementExpiredIntegrationEvent>
{
    public async Task HandleAsync(ConsumeContext<PlacementExpiredIntegrationEvent> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        using Activity? activity = ReportingTelemetry.ActivitySource.StartActivity("reporting.project.placement_expired");
        activity?.SetTag("orbit.event_id", context.EventId);

        PlacementExpiredIntegrationEvent msg = context.Message;
        await projection.ApplyPlacementExpiredAsync(
            msg.OccurredAt,
            msg.StoreId,
            context.EventType,
            cancellationToken).ConfigureAwait(false);
    }
}

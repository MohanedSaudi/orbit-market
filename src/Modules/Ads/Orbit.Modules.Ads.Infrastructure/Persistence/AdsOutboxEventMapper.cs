using Orbit.BuildingBlocks.Domain;
using Orbit.BuildingBlocks.Infrastructure.Persistence;
using Orbit.Modules.Ads.Contracts.IntegrationEvents;
using Orbit.Modules.Ads.Domain.Campaigns.Events;
using Orbit.Modules.Ads.Domain.Clicks.Events;
using Orbit.Modules.Ads.Domain.Placements.Events;
using Orbit.Modules.Ads.Domain.Wallet.Events;

namespace Orbit.Modules.Ads.Infrastructure.Persistence;

internal sealed class AdsOutboxEventMapper : IOutboxEventMapper
{
    public OutboxEventDescriptor? Map(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        return domainEvent switch
        {
            CampaignActivatedDomainEvent e => OutboxEventDescriptor.Create(
                AdsEventTypes.CampaignActivated,
                new CampaignActivatedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.CampaignId.Value,
                    e.StoreId),
                e.Version),

            CampaignPausedDomainEvent e => OutboxEventDescriptor.Create(
                AdsEventTypes.CampaignPaused,
                new CampaignPausedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.CampaignId.Value,
                    e.StoreId,
                    e.Reason),
                e.Version),

            CampaignBudgetExhaustedDomainEvent e => OutboxEventDescriptor.Create(
                AdsEventTypes.CampaignBudgetExhausted,
                new CampaignBudgetExhaustedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.CampaignId.Value,
                    e.StoreId,
                    e.BudgetDate,
                    e.DailyLimit.MinorUnits,
                    e.DailyLimit.Currency.Code),
                e.Version),

            PlacementBookedDomainEvent e => OutboxEventDescriptor.Create(
                AdsEventTypes.PlacementBooked,
                new PlacementBookedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.BookingId.Value,
                    e.SlotId.Value,
                    e.StoreId,
                    e.StartsAt,
                    e.EndsAt,
                    e.TotalFee.MinorUnits,
                    e.TotalFee.Currency.Code),
                e.Version),

            PlacementExpiredDomainEvent e => OutboxEventDescriptor.Create(
                AdsEventTypes.PlacementExpired,
                new PlacementExpiredIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.BookingId.Value,
                    e.SlotId.Value,
                    e.StoreId),
                e.Version),

            AdWalletToppedUpDomainEvent e => OutboxEventDescriptor.Create(
                AdsEventTypes.AdWalletToppedUp,
                new AdWalletToppedUpIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.WalletId.Value,
                    e.StoreId,
                    e.Amount.MinorUnits,
                    e.NewBalance.MinorUnits,
                    e.Amount.Currency.Code,
                    e.Reference),
                e.Version),

            AdWalletLowDomainEvent e => OutboxEventDescriptor.Create(
                AdsEventTypes.AdWalletLow,
                new AdWalletLowIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.WalletId.Value,
                    e.StoreId,
                    e.Balance.MinorUnits,
                    e.Threshold.MinorUnits,
                    e.Balance.Currency.Code),
                e.Version),

            AdClickChargedDomainEvent e => OutboxEventDescriptor.Create(
                AdsEventTypes.AdClickCharged,
                new AdClickChargedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ClickId.Value,
                    e.AuctionId,
                    e.CampaignId.Value,
                    e.StoreId,
                    e.ProductId,
                    e.SlotPosition,
                    e.ChargedAmount.MinorUnits,
                    e.ChargedAmount.Currency.Code),
                e.Version),

            InvalidClickDiscardedDomainEvent e => OutboxEventDescriptor.Create(
                AdsEventTypes.InvalidClickDiscarded,
                new InvalidClickDiscardedIntegrationEvent(
                    e.EventId,
                    e.OccurredAt,
                    e.ClickId.Value,
                    e.AuctionId,
                    e.CampaignId.Value,
                    e.StoreId,
                    e.ProductId,
                    e.Reason),
                e.Version),

            _ => null,
        };
    }
}
